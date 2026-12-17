"""Run backlog tasks with agents, one at a time. Design: docs/agent-workflow.md.

Usage: python3 orchestrator/run.py [--dry-run | --once]
"""

import argparse
import subprocess
import sys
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


def _git(root: Path, *arguments: str) -> str:
    try:
        process = subprocess.run(["git", *arguments], cwd=root, capture_output=True, encoding="utf-8", errors="replace")
    except OSError as error:
        raise OrchestratorError(f"cannot run git: {error}") from error
    if process.returncode != 0:
        raise OrchestratorError(f"git {arguments[0]} failed: {process.stderr.strip()}")
    return process.stdout


def changed_files(root: Path) -> list[str]:
    """Return tracked and untracked changes; a rename counts as a deletion and a new file."""
    status = _git(root, "status", "--porcelain=v1", "-z", "--untracked-files=all", "--no-renames")
    return sorted(entry[3:] for entry in status.split("\0") if entry)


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


def implement(task: Task, agent: Agent, run_gate: Gate, root: Path) -> Failure | None:
    """Run the agent and the gate until both pass; return the last failure when they do not."""
    index = (root / "backlog" / backlog.INDEX_NAME).read_bytes()
    head = _git(root, "rev-parse", "HEAD")
    feedback = None
    failure = None
    for attempt in range(1, MAX_ATTEMPTS + 1):
        print(f"{task.id}: attempt {attempt} of {MAX_ATTEMPTS} ({task.model})", flush=True)
        result = agent(task, agents.build_prompt(task, feedback))
        # Not retried: a broken process or a changed history needs the owner.
        if not result.completed:
            return Failure("agent", result.output, attempt)
        print(result.output, flush=True)
        if _git(root, "rev-parse", "HEAD") != head:
            return Failure("agent", f"The agent changed HEAD, which was {head.strip()}", attempt)

        if violations := _path_violations(task, root, index):
            output = _limit(["Changed files outside `Allowed paths`:", *violations])
            failure = Failure("allowed paths", output, attempt)
        else:
            gate_result = run_gate()
            if gate_result.passed:
                return None
            failure = Failure(f"gate: {gate_result.step}", gate_result.output, attempt)
        feedback = f"Step: {failure.step}\n\n~~~\n{failure.output}\n~~~"
        print(f"{task.id}: failed at {failure.step}", flush=True)
    return failure


def _block(task: Task, failure: Failure, root: Path) -> None:
    """Record the failure for the owner; the changes stay in the working tree."""
    report = root / "backlog" / f"{task.id}.failure.md"
    report.write_text(
        f"# {task.id} failed\n\n- Step: {failure.step}\n- Attempts: {failure.attempts}\n\n~~~\n{failure.output}\n~~~\n",
        encoding="utf-8",
    )
    backlog.set_status(task.id, "blocked", root / "backlog")
    print(f"{task.id}: blocked at {failure.step}, see {report.relative_to(root)}")


def run(agent: Agent, run_gate: Gate, root: Path, dry_run: bool) -> int:
    if problems := backlog.validate(root / "backlog"):
        raise OrchestratorError("the backlog is invalid:\n" + "\n".join(problems))
    # A dry run changes nothing, so it also works with uncommitted changes.
    if not dry_run and (changes := changed_files(root)):
        raise OrchestratorError("the working tree is not clean:\n" + _limit(changes))

    task = backlog.next_task(root / "backlog")
    if task is None:
        print("No task is ready")
        return 0
    if dry_run:
        print(f"Next task: {task.id} {task.title} ({task.model})\n\n{agents.build_prompt(task)}", end="")
        return 0

    backlog.set_status(task.id, "doing", root / "backlog")
    if failure := implement(task, agent, run_gate, root):
        _block(task, failure, root)
        return 1
    # E01-T011 adds the review and the commit here, and then the loop over the next tasks.
    print(f"{task.id}: the gate is green. Review and commit the changes; the task stays `doing`.")
    return 0


def main(
    arguments: list[str] | None = None,
    agent: Agent = agents.run_implementer,
    run_gate: Gate = gate.run_gate,
    root: Path = REPOSITORY_ROOT,
) -> int:
    parser = argparse.ArgumentParser(description="Run backlog tasks with agents, one at a time.")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--dry-run", action="store_true", help="print the next task and its prompt, call no agent")
    modes.add_argument(
        "--once", action="store_true", help="stop after one task (always the case until tasks are committed, E01-T011)"
    )
    options = parser.parse_args(arguments)
    try:
        return run(agent, run_gate, root, options.dry_run)
    except (OrchestratorError, backlog.BacklogError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
