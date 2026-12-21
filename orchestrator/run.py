"""Run backlog tasks with agents, one at a time. Design: docs/agent-workflow.md.

Usage: python3 orchestrator/run.py [--dry-run | --once]
"""

import argparse
import os
import subprocess
import sys
import tempfile
from collections.abc import Callable
from pathlib import Path
from typing import NamedTuple

import agents
import backlog
import gate
from agents import AgentResult
from backlog import Task
from gate import GateResult

REPOSITORY_ROOT = Path(__file__).resolve().parent.parent
MAX_ATTEMPTS = 3  # The first attempt and at most 2 retries.

Agent = Callable[[Task, str], AgentResult]
Gate = Callable[[], GateResult]


class OrchestratorError(Exception):
    """The orchestrator cannot start or continue."""


class Failure(NamedTuple):
    step: str
    output: str
    attempts: int


def _git(root: Path, *arguments: str, index: Path | None = None) -> str:
    """Run git, optionally with another index file than the one of the repository."""
    environment = os.environ | ({"GIT_INDEX_FILE": str(index)} if index else {})
    try:
        process = subprocess.run(
            ["git", *arguments], cwd=root, env=environment, capture_output=True, encoding="utf-8", errors="replace"
        )
    except OSError as error:
        raise OrchestratorError(f"cannot run git: {error}") from error
    if process.returncode != 0:
        raise OrchestratorError(f"git {arguments[0]} failed: {process.stderr.strip()}")
    return process.stdout


def changed_files(root: Path) -> list[str]:
    """Return tracked and untracked changes; a rename counts as a deletion and a new file."""
    status = _git(root, "status", "--porcelain=v1", "-z", "--untracked-files=all", "--no-renames")
    return sorted(entry[3:] for entry in status.split("\0") if entry)


def full_diff(root: Path) -> str:
    """Return the diff between HEAD and the working tree, including new files."""
    # A temporary index: staged changes would break `git restore <path>` for the implementer.
    with tempfile.TemporaryDirectory() as directory:
        index = Path(directory) / "index"
        _git(root, "read-tree", "HEAD", index=index)
        _git(root, "add", "--all", index=index)
        return _git(root, "diff", "--cached", "--no-color", "--no-ext-diff", "HEAD", index=index)


def _read(path: Path) -> bytes | None:
    return path.read_bytes() if path.is_file() else None


def _path_violations(task: Task, root: Path, index: bytes) -> list[str]:
    """Return changed files outside `Allowed paths`; undo changes to the index, which holds the task status."""
    index_name = f"backlog/{backlog.INDEX_NAME}"
    violations = [
        path for path in changed_files(root) if path != index_name and not backlog.is_allowed(path, task.allowed_paths)
    ]
    if _read(root / index_name) != index and not backlog.is_allowed(index_name, task.allowed_paths):
        (root / index_name).write_bytes(index)
        violations.append(f"{index_name} (already restored)")
    return violations


def _limit(lines: list[str]) -> str:
    if len(lines) > gate.MAX_LINES:
        lines = [*lines[: gate.MAX_LINES - 1], f"... {len(lines) - gate.MAX_LINES + 1} more lines"]
    return "\n".join(lines)


def _implement(task: Task, agent: Agent, feedback: str | None, head: str, root: Path, attempt: int) -> Failure | None:
    """Run the implementer once; a failure here needs the owner."""
    result = agent(task, agents.build_prompt(task, feedback))
    if not result.completed:
        return Failure("agent", result.output, attempt)
    print(result.output, flush=True)
    if _git(root, "rev-parse", "HEAD") != head:
        return Failure("agent", f"The agent changed HEAD, which was {head.strip()}", attempt)
    return None


def _check(task: Task, run_gate: Gate, index: bytes, root: Path, attempt: int) -> Failure | None:
    """Check the allowed paths and then the gate."""
    if violations := _path_violations(task, root, index):
        output = _limit(["Changed files outside `Allowed paths`:", *violations])
        return Failure("allowed paths", output, attempt)
    result = run_gate()
    return None if result.passed else Failure(f"gate: {result.step}", result.output, attempt)


def complete(task: Task, agent: Agent, reviewer: Agent, run_gate: Gate, root: Path) -> Failure | None:
    """Repeat implementer, gate and review until all pass; return the last failure when they do not."""
    index = (root / "backlog" / backlog.INDEX_NAME).read_bytes()
    head = _git(root, "rev-parse", "HEAD")
    feedback = None
    failure = None
    review_only = False
    for attempt in range(1, MAX_ATTEMPTS + 1):
        print(f"{task.id}: attempt {attempt} of {MAX_ATTEMPTS} ({task.model})", flush=True)
        if not review_only:
            if failure := _implement(task, agent, feedback, head, root, attempt):
                return failure
            failure = _check(task, run_gate, index, root, attempt)

        if review_only or failure is None:
            result = reviewer(task, agents.build_review_prompt(task, full_diff(root)))
            if not result.completed:
                return Failure("reviewer", result.output, attempt)
            review = agents.parse_review(result.output)
            if review and review.approved:
                print(f"{task.id}: approved", flush=True)
                return None
            # The implementer cannot fix an unreadable answer, so the next attempt only asks for a new review.
            review_only = review is None
            if review is None:
                lines = ["The reviewer did not answer with the expected JSON:", *result.output.splitlines()]
            else:
                lines = [f"- {reason}" for reason in review.reasons] or ["The reviewer gave no reasons"]
            failure = Failure("review", _limit(lines), attempt)

        feedback = f"Step: {failure.step}\n\n~~~\n{failure.output}\n~~~"
        print(f"{task.id}: failed at {failure.step}\n{failure.output}", flush=True)
    return failure


def commit_message(task: Task) -> str:
    """Return `<commit>: <title> [<id>]`; the title keeps its first letter when it starts with an acronym or a name."""
    title = task.title
    first_word = title.split()[0]
    if first_word[1:] == first_word[1:].lower():
        title = title[0].lower() + title[1:]
    return f"{task.commit}: {title} [{task.id}]"


def _commit(task: Task, root: Path) -> Failure | None:
    """Commit the task changes together with the status `done`; nothing is pushed."""
    backlog.set_status(task.id, "done", root / "backlog")
    try:
        _git(root, "add", "--all")
        _git(root, "commit", "--quiet", "-m", commit_message(task))
    except OrchestratorError as error:
        _git(root, "reset", "--quiet")
        return Failure("commit", str(error), 1)
    print(f"{task.id}: committed", flush=True)
    return None


def _block(task: Task, failure: Failure, root: Path) -> None:
    """Record the failure for the owner; the changes stay in the working tree."""
    report = root / "backlog" / f"{task.id}.failure.md"
    report.write_text(
        f"# {task.id} failed\n\n- Step: {failure.step}\n- Attempts: {failure.attempts}\n\n~~~\n{failure.output}\n~~~\n",
        encoding="utf-8",
    )
    backlog.set_status(task.id, "blocked", root / "backlog")
    print(f"{task.id}: blocked at {failure.step}, see {report.relative_to(root)}")


def _print_summary(root: Path) -> None:
    entries = backlog.load_index(root / "backlog")
    for status, label in (("done", "Done"), ("blocked", "Blocked"), ("doing", "In progress"), ("todo", "Waiting")):
        ids = [entry["id"] for entry in entries if entry["status"] == status]
        print(f"{label} ({len(ids)}): {', '.join(ids) or '-'}")


def _run_task(task: Task, agent: Agent, reviewer: Agent, run_gate: Gate, root: Path) -> bool:
    backlog.set_status(task.id, "doing", root / "backlog")
    failure = complete(task, agent, reviewer, run_gate, root) or _commit(task, root)
    if failure:
        _block(task, failure, root)
    return failure is None


def run(agent: Agent, reviewer: Agent, run_gate: Gate, root: Path, dry_run: bool, once: bool) -> int:
    """Run ready tasks in order; stop at the first blocked one, whose changes stay in the working tree."""
    succeeded = True
    while succeeded:
        # Checked before every task, because a task may change the backlog.
        if problems := backlog.validate(root / "backlog"):
            raise OrchestratorError("the backlog is invalid:\n" + "\n".join(problems))
        # A dry run changes nothing, so it also works with uncommitted changes.
        if not dry_run and (changes := changed_files(root)):
            raise OrchestratorError("the working tree is not clean:\n" + _limit(changes))

        task = backlog.next_task(root / "backlog")
        if task is None:
            print("No task is ready")
            break
        if dry_run:
            print(f"Next task: {task.id} {task.title} ({task.model})\n\n{agents.build_prompt(task)}", end="")
            return 0
        succeeded = _run_task(task, agent, reviewer, run_gate, root)
        if once:
            break
    _print_summary(root)
    return 0 if succeeded else 1


def main(
    arguments: list[str] | None = None,
    agent: Agent = agents.run_implementer,
    reviewer: Agent = agents.run_reviewer,
    run_gate: Gate = gate.run_gate,
    root: Path = REPOSITORY_ROOT,
) -> int:
    parser = argparse.ArgumentParser(description="Run backlog tasks with agents, one at a time.")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--dry-run", action="store_true", help="print the next task and its prompt, call no agent")
    modes.add_argument("--once", action="store_true", help="stop after one task")
    options = parser.parse_args(arguments)
    try:
        return run(agent, reviewer, run_gate, root, options.dry_run, options.once)
    except (OrchestratorError, backlog.BacklogError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
