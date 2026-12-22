"""Run backlog tasks with agents, one at a time. Design: docs/agent-workflow.md.

Usage: python3 orchestrator/run.py [--dry-run | --once | --approve ID | --resume ID] [--max-tasks N] [--max-cost USD]
"""

import argparse
import dataclasses
import json
import os
import shutil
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

# Claude Code denies agent writes to `.claude/`. The implementer writes the new file version here instead,
# and the owner applies it with `--approve`.
PROTECTED = ".claude/"
PROPOSAL = "backlog/proposal/"

# Files the orchestrator writes: an agent may change them only when `Allowed paths` list them.
INDEX = f"backlog/{backlog.INDEX_NAME}"
INBOX = f"backlog/{backlog.INBOX_NAME}"
METRICS = "backlog/metrics.jsonl"

REPORT_HEADING = "## Last answer of the implementer"

LIMIT_EXIT_CODE = 2

Agent = Callable[[Task, str], AgentResult]
Gate = Callable[[], GateResult]


class OrchestratorError(Exception):
    """The orchestrator cannot start or continue."""


class UsageLimitReached(Exception):
    """An agent stopped because the usage limit of the plan was hit; the message has the reset time."""


@dataclasses.dataclass
class Totals:
    """What one `run.py` call has used; the cost is the client's estimate at list price."""

    tasks: int = 0
    turns: int = 0
    cost: float = 0.0

    def add(self, records: list[dict]) -> None:
        self.turns += sum(record["num_turns"] for record in records)
        self.cost += sum(record["total_cost_usd"] for record in records)

    def line(self) -> str:
        return f"Run total: {self.tasks} tasks, {self.turns} turns, {self.cost:.4f} USD estimated"


class Failure(NamedTuple):
    step: str
    output: str
    attempts: int
    report: str = ""  # The last answer of the implementer; it often says what the owner must do.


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


def _proposals(root: Path) -> dict[str, Path]:
    """Return the proposed files by the `.claude/` path they replace."""
    return {
        PROTECTED + path.removeprefix(PROPOSAL): root / path
        for path in changed_files(root)
        if path.startswith(PROPOSAL) and (root / path).is_file() and not (root / path).is_symlink()
    }


def full_diff(root: Path, *paths: str) -> str:
    """Return the diff between HEAD and the working tree, including new files; proposals show as applied."""
    # A temporary index: staged changes would break `git restore <path>` for the implementer.
    with tempfile.TemporaryDirectory() as directory:
        index = Path(directory) / "index"
        _git(root, "read-tree", "HEAD", index=index)
        _git(root, "add", "--all", index=index)
        for target, proposal in _proposals(root).items():
            blob = _git(root, "hash-object", "-w", "--", str(proposal)).strip()
            _git(root, "update-index", "--add", "--cacheinfo", f"100644,{blob},{target}", index=index)
            _git(root, "update-index", "--force-remove", "--", str(proposal.relative_to(root)), index=index)
        return _git(root, "diff", "--cached", "--no-color", "--no-ext-diff", "HEAD", "--", *paths, index=index)


def _read(path: Path) -> bytes | None:
    return path.read_bytes() if path.is_file() else None


def _restore(path: Path, content: bytes | None) -> None:
    """Give a file its earlier content; None means that it did not exist."""
    if content is None:
        path.unlink(missing_ok=True)
    else:
        path.write_bytes(content)


def _path_violations(
    task: Task, root: Path, index: bytes, inbox: bytes | None, metrics: bytes | None
) -> list[str]:
    """Return changed files outside `Allowed paths`; undo changes to the index, the inbox and the metrics.

    These are compared with the given content, not with HEAD, so what the orchestrator wrote does not count.
    Neither does the failure file, which a resumed task removes.
    """
    expected = {INDEX: index, INBOX: inbox, METRICS: metrics}
    targets = {str(proposal.relative_to(root)): target for target, proposal in _proposals(root).items()}
    violations = [
        path
        for path in changed_files(root)
        if path not in expected
        and path != _failure_name(task.id)
        and not backlog.is_allowed(targets.get(path, path), task.allowed_paths)
    ]
    for name, content in expected.items():
        if _read(root / name) != content and not backlog.is_allowed(name, task.allowed_paths):
            _restore(root / name, content)
            violations.append(f"{name} (already restored)")
    return violations


def _failure_name(task_id: str) -> str:
    return f"backlog/{task_id}.failure.md"


def _inbox_entries(root: Path) -> list[str]:
    content = _read(root / INBOX) or b""
    return [line for line in content.decode(errors="replace").splitlines() if line.strip()]


def _append(name: str, rows: list[dict], root: Path) -> None:
    """Append one JSON line per row to a file."""
    if not rows:
        return
    content = _read(root / name) or b""
    if content and not content.endswith(b"\n"):
        content += b"\n"
    lines = "".join(json.dumps(row, ensure_ascii=False) + "\n" for row in rows)
    # An escape in the JSON of an agent can produce a character that UTF-8 cannot encode.
    (root / name).write_bytes(content + lines.encode(errors="replace"))


def _store(task: Task, findings: list[dict[str, str]], root: Path) -> None:
    """Append one line per finding to the inbox."""
    _append(INBOX, [{"task": task.id, **finding} for finding in findings], root)


def _observe(
    task: Task, role: str, attempt: int, model: str, effort: str, records: list[dict], findings: list[dict[str, str]]
) -> Callable[[AgentResult], None]:
    """Return a function that keeps the metrics and denials of an agent run, and stops on the usage limit."""

    def observe(result: AgentResult) -> None:
        if result.metrics is not None:
            records.append(
                {
                    "task": task.id,
                    "role": role,
                    "attempt": attempt,
                    "model": agents.MODEL_IDS[model],
                    "effort": effort,
                    **result.metrics,
                }
            )
        for denial in result.denials:
            text = f"The agent was denied the tool {denial['tool']}: {denial['target']}"
            _collect(findings, "orchestrator", [{"type": "process", "text": text, "path": ""}])
        if result.limit:
            raise UsageLimitReached(result.output)

    return observe


def _collect(findings: list[dict[str, str]], source: str, new: list[dict[str, str]]) -> None:
    """Add the findings that an earlier attempt did not report."""
    for finding in new:
        entry = {"source": source, **finding}
        if entry not in findings:
            findings.append(entry)


def _limit(lines: list[str]) -> str:
    if len(lines) > gate.MAX_LINES:
        lines = [*lines[: gate.MAX_LINES - 1], f"... {len(lines) - gate.MAX_LINES + 1} more lines"]
    return "\n".join(lines)


def _implement(
    task: Task,
    agent: Agent,
    feedback: str | None,
    head: str,
    root: Path,
    attempt: int,
    observe: Callable[[AgentResult], None],
) -> tuple[Failure | None, str]:
    """Run the implementer once and return its answer; a failure here needs the owner."""
    result = agent(task, agents.build_prompt(task, feedback))
    observe(result)
    if not result.completed:
        return Failure("agent", result.output, attempt), ""
    print(result.output, flush=True)
    if _git(root, "rev-parse", "HEAD") != head:
        return Failure("agent", f"The agent changed HEAD, which was {head.strip()}", attempt, result.output), ""
    return None, result.output


def _collect_flaky(findings: list[dict[str, str]], result: GateResult) -> None:
    for test in result.flaky:
        text = f"Flaky test: {test} failed in the gate and passed when it ran again. Make it deterministic."
        _collect(findings, "orchestrator", [{"type": "defect", "text": text, "path": ""}])


def _check(
    task: Task,
    run_gate: Gate,
    baseline: tuple[bytes, bytes | None, bytes | None],
    root: Path,
    attempt: int,
    findings: list[dict[str, str]],
) -> Failure | None:
    """Check the allowed paths, the inbox of a triage task and then the gate."""
    if violations := _path_violations(task, root, *baseline):
        output = _limit(["Changed files outside `Allowed paths`:", *violations])
        return Failure("allowed paths", output, attempt)
    if task.triage and (entries := _inbox_entries(root)):
        header = f"{INBOX} still has {len(entries)} entries; turn each into a change task or discard it with a reason:"
        return Failure("inbox", _limit([header, *entries]), attempt)
    result = run_gate()
    _collect_flaky(findings, result)
    return None if result.passed else Failure(f"gate: {result.step}", result.output, attempt)


def complete(
    task: Task,
    agent: Agent,
    reviewer: Agent,
    run_gate: Gate,
    root: Path,
    findings: list[dict[str, str]],
    records: list[dict],
    resumed: str | None = None,
) -> Failure | None:
    """Repeat implementer, gate and review until all pass; return the last failure when they do not.

    With `resumed`, the last answer of the implementer of a blocked task, the first attempt runs no implementer:
    it checks and reviews the changes that are already in the working tree.
    A retry that changes nothing ends the loop: another one would fail in the same way.
    What the agents report in any attempt is added to `findings`, and their usage to `records`.
    Raises `UsageLimitReached` when an agent hits the usage limit of the plan.
    """
    baseline = ((root / INDEX).read_bytes(), _read(root / INBOX), _read(root / METRICS))
    head = _git(root, "rev-parse", "HEAD")
    feedback = None
    failure = None
    report = resumed or ""
    review_only = False
    runs = 0  # Of the implementer; a review-only attempt does not raise its effort.
    for attempt in range(1, MAX_ATTEMPTS + 1):
        check_only = resumed is not None and attempt == 1
        if review_only:
            model, effort = agents.REVIEWER_MODEL, agents.REVIEWER_EFFORT
        else:
            model, effort = task.model, agents.implementer_effort(task, runs)
        label = "no implementer" if check_only else f"{agents.MODEL_IDS[model]}, effort {effort}"
        print(f"{task.id}: attempt {attempt} of {MAX_ATTEMPTS} ({label})", flush=True)
        if check_only:
            if agents.FOLLOWUPS_BLOCK.search(report):
                _collect(findings, "implementer", agents.parse_followups(report))
            failure = _check(task, run_gate, baseline, root, attempt, findings)
        elif not review_only:
            previous, before = failure, full_diff(root)
            runs += 1
            # The agent reads the effort from the task.
            current = dataclasses.replace(task, effort=effort)
            observe = _observe(task, "implementer", attempt, model, effort, records, findings)
            problem, answer = _implement(current, agent, feedback, head, root, attempt, observe)
            if problem:
                return problem if problem.report else problem._replace(report=report)
            report = answer
            _collect(findings, "implementer", agents.parse_followups(report))
            stuck = previous is not None and full_diff(root) == before
            if stuck and previous.step == "review":
                print(f"{task.id}: the retry changed nothing, stopping", flush=True)
                return previous._replace(attempts=attempt, report=report)
            # A gate failure can be flaky, so the gate runs again even without changes.
            failure = _check(task, run_gate, baseline, root, attempt, findings)
            if failure and stuck:
                print(f"{task.id}: the retry changed nothing, stopping", flush=True)
                return failure._replace(report=report)

        if review_only or failure is None:
            result = reviewer(task, agents.build_review_prompt(task, full_diff(root)))
            model, effort = agents.REVIEWER_MODEL, agents.REVIEWER_EFFORT
            _observe(task, "reviewer", attempt, model, effort, records, findings)(result)
            if not result.completed:
                return Failure("reviewer", result.output, attempt, report)
            review = agents.parse_review(result.output)
            if review:
                notes = [{"type": "review-note", "text": note, "path": ""} for note in review.notes]
                _collect(findings, "reviewer", notes)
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
    return failure._replace(report=report)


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
    report = root / _failure_name(task.id)
    text = f"# {task.id} failed\n\n- Step: {failure.step}\n- Attempts: {failure.attempts}\n"
    text += f"\n~~~\n{failure.output}\n~~~\n"
    if failure.report:
        text += f"\n{REPORT_HEADING}\n\n{failure.report}\n"
    report.write_text(text, encoding="utf-8")
    backlog.set_status(task.id, "blocked", root / "backlog")
    print(f"{task.id}: blocked at {failure.step}, see {report.relative_to(root)}")


def _print_summary(root: Path) -> None:
    entries = backlog.load_index(root / "backlog")
    labels = {
        "done": "Done",
        "approval": "Needs approval",
        "blocked": "Blocked",
        "doing": "In progress",
        "todo": "Waiting",
    }
    for status, label in labels.items():
        ids = [entry["id"] for entry in entries if entry["status"] == status]
        print(f"{label} ({len(ids)}): {', '.join(ids) or '-'}")


def _pause(task: Task, root: Path) -> None:
    """Undo an attempt that the usage limit stopped, so that the task starts again from scratch."""
    _git(root, "restore", "--source=HEAD", "--staged", "--worktree", "--", ".")
    _git(root, "clean", "--quiet", "-d", "--force")
    shutil.rmtree(root / PROPOSAL, ignore_errors=True)
    backlog.set_status(task.id, "todo", root / "backlog")


def _run_task(
    task: Task,
    agent: Agent,
    reviewer: Agent,
    run_gate: Gate,
    root: Path,
    totals: Totals,
    resumed: str | None = None,
) -> bool:
    backlog.set_status(task.id, "doing", root / "backlog")
    findings: list[dict[str, str]] = []
    records: list[dict] = []
    try:
        failure = complete(task, agent, reviewer, run_gate, root, findings, records, resumed)
    except UsageLimitReached:
        # A resumed task keeps its changes: they are the work of an earlier run.
        if resumed is None:
            _pause(task, root)
        raise
    finally:
        totals.add(records)
    # Part of the task commit, also when the task is blocked: the owner tunes with what a failure cost.
    _append(METRICS, records, root)
    if failure is None:
        # Stored before the commit or the approval, so that the lines are part of the task commit.
        inbox = _read(root / INBOX)
        _store(task, findings, root)
        if _proposals(root):
            backlog.set_status(task.id, "approval", root / "backlog")
            print(f"{task.id}: needs your approval, run: python3 orchestrator/run.py --approve {task.id}")
            return False
        if failure := _commit(task, root):
            _restore(root / INBOX, inbox)
    if failure:
        _block(task, failure, root)
    else:
        totals.tasks += 1
    return failure is None


def _confirm(question: str) -> bool:
    try:
        return input(question).strip().lower() in ("y", "yes")
    except EOFError:
        return False


def _load_with_status(task_id: str, status: str, problem: str, root: Path) -> Task:
    """Load a task the owner named; `problem` completes the message when it has another status."""
    directory = root / "backlog"
    entry = next((entry for entry in backlog.load_index(directory) if entry["id"] == task_id), None)
    if entry is None or entry["status"] != status:
        raise OrchestratorError(f"{task_id} {problem}")
    return backlog.load_task(directory / entry["file"])


def resume(task_id: str, agent: Agent, reviewer: Agent, run_gate: Gate, root: Path) -> int:
    """Check, review and commit the changes a blocked task left in the working tree, after the owner fixed the cause.

    The implementer runs only when the gate or the reviewer still finds a problem.
    """
    if problems := backlog.validate(root / "backlog"):
        raise OrchestratorError("the backlog is invalid:\n" + "\n".join(problems))
    task = _load_with_status(task_id, "blocked", "is not blocked", root)
    # Checked here, because the implementer must not undo changes of the owner.
    index = (root / INDEX).read_bytes()
    if violations := _path_violations(task, root, index, _read(root / INBOX), _read(root / METRICS)):
        raise OrchestratorError(_limit(["changed files outside `Allowed paths`:", *violations]))
    failure_file = root / _failure_name(task_id)
    content = _read(failure_file)
    report = (content or b"").decode(errors="replace").partition(f"\n{REPORT_HEADING}\n")[2].strip()
    failure_file.unlink(missing_ok=True)
    totals = Totals()
    try:
        succeeded = _run_task(task, agent, reviewer, run_gate, root, totals, report)
    except BaseException as error:
        _restore(failure_file, content)
        backlog.set_status(task_id, "blocked", root / "backlog")
        if not isinstance(error, UsageLimitReached):
            raise
        print(f"{task_id}: plan usage limit reached, the changes are kept and the task is still blocked")
        print(f"{error}\n{totals.line()}")
        return LIMIT_EXIT_CODE
    print(totals.line())
    return 0 if succeeded else 1


def approve(task_id: str, run_gate: Gate, root: Path, confirm: Callable[[str], bool]) -> int:
    """Show the proposed `.claude/` changes; when the owner accepts, apply them, run the gate and commit."""
    directory = root / "backlog"
    task = _load_with_status(task_id, "approval", "does not need approval", root)
    print(full_diff(root, PROTECTED), flush=True)
    print("All changed files:", *changed_files(root), sep="\n  ", flush=True)
    if not confirm(f"Apply these changes and commit {task_id}? [y/N] "):
        print(f"Nothing changed. Edit {PROPOSAL} if needed and approve again.")
        return 1

    index = (directory / backlog.INDEX_NAME).read_bytes()
    # The inbox was checked before the review; since then only the orchestrator has added to it.
    if violations := _path_violations(task, root, index, _read(root / INBOX), _read(root / METRICS)):
        raise OrchestratorError(_limit(["changed files outside `Allowed paths`:", *violations]))
    for target, proposal in _proposals(root).items():
        (root / target).parent.mkdir(parents=True, exist_ok=True)
        (root / target).write_bytes(proposal.read_bytes())
    result = run_gate()
    if not result.passed:
        raise OrchestratorError(f"gate: {result.step}; fix it and approve again\n{result.output}")
    findings: list[dict[str, str]] = []
    _collect_flaky(findings, result)
    inbox = _read(root / INBOX)
    _store(task, findings, root)
    shutil.rmtree(root / PROPOSAL, ignore_errors=True)
    if failure := _commit(task, root):
        _restore(root / INBOX, inbox)
        backlog.set_status(task_id, "approval", directory)
        raise OrchestratorError(f"{failure.output}; fix it and approve again")
    return 0


def run(
    agent: Agent,
    reviewer: Agent,
    run_gate: Gate,
    root: Path,
    dry_run: bool,
    once: bool,
    max_tasks: int | None = None,
    max_cost: float | None = None,
) -> int:
    """Run ready tasks in order; stop at the first one that needs the owner and keep its changes.

    Also stops after `max_tasks` committed tasks, and starts no task once the estimated spend reached `max_cost`.
    Exit code 2: the usage limit of the plan was hit; the attempt is undone and the task is `todo` again.
    """
    succeeded = True
    totals = Totals()
    while succeeded:
        if not dry_run and max_tasks is not None and totals.tasks >= max_tasks:
            print(f"Stopping: {totals.tasks} tasks committed, the limit is {max_tasks}")
            break
        if not dry_run and max_cost is not None and totals.cost >= max_cost:
            print(f"Stopping: {totals.cost:.4f} USD estimated, the limit is {max_cost:g}")
            break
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
        try:
            succeeded = _run_task(task, agent, reviewer, run_gate, root, totals)
        except UsageLimitReached as limit:
            print(f"{task.id}: plan usage limit reached, the attempt was undone and the task is todo again")
            print(f"{limit}\n{totals.line()}")
            return LIMIT_EXIT_CODE
        if once:
            break
    _print_summary(root)
    print(totals.line())
    return 0 if succeeded else 1


def main(
    arguments: list[str] | None = None,
    agent: Agent = agents.run_implementer,
    reviewer: Agent = agents.run_reviewer,
    run_gate: Gate = gate.run_gate,
    root: Path = REPOSITORY_ROOT,
    confirm: Callable[[str], bool] = _confirm,
) -> int:
    parser = argparse.ArgumentParser(description="Run backlog tasks with agents, one at a time.")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--dry-run", action="store_true", help="print the next task and its prompt, call no agent")
    modes.add_argument("--once", action="store_true", help="stop after one task")
    modes.add_argument("--approve", metavar="ID", help="review and apply the `.claude/` changes a task proposes")
    modes.add_argument(
        "--resume", metavar="ID", help="check, review and commit the changes a blocked task left in the working tree"
    )
    parser.add_argument("--max-tasks", type=int, metavar="N", help="stop after N committed tasks")
    parser.add_argument(
        "--max-cost", type=float, metavar="USD", help="start no new task once the estimated spend reached USD"
    )
    options = parser.parse_args(arguments)
    try:
        if options.approve:
            return approve(options.approve, run_gate, root, confirm)
        if options.resume:
            return resume(options.resume, agent, reviewer, run_gate, root)
        return run(
            agent, reviewer, run_gate, root, options.dry_run, options.once, options.max_tasks, options.max_cost
        )
    except (OrchestratorError, backlog.BacklogError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    try:
        exit_code = main()
    finally:
        # The compiler server outlives the run; free its memory once no task builds anymore.
        gate.stop_build_servers()
    sys.exit(exit_code)
