"""Run backlog tasks with agents, one at a time. Design: docs/agent-workflow.md.

Usage: python3 orchestrator/run.py [--dry-run | --once | --approve ID | --resume ID] [--max-tasks N] [--max-cost USD]
                                   [--cpus N]
       python3 orchestrator/run.py --stop [--now]
"""

import argparse
import contextlib
import dataclasses
import enum
import fcntl
import functools
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
from collections.abc import Callable, Iterator, Mapping
from datetime import UTC, datetime
from pathlib import Path
from typing import IO, NamedTuple

import agents
import backlog
import blocker
import cpu_limit
import efficiency
import gate
import rules_check
from agents import AgentResult
from backlog import RULES_FOLDER, Task
from gate import GateResult, Runner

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
# Metrics of attempts that were stopped, which cannot stay in the tree; ignored by git until they are moved.
PENDING_METRICS = "backlog/.metrics-pending.jsonl"

REPORT_HEADING = "## Last answer of the implementer"
# The last section of a failure file, always written: what `--resume` reads is then never part of the answer.
FINDINGS_HEADING = "## Findings of all attempts"
GATE_STEP = "gate: "
RULES_STEP = "rules check"
REVIEW_STEP = "review"
SECURITY_REVIEW_STEP = "security review"

# A task that changes a file whose path starts with one of these also needs the approval of the security reviewer.
SECURITY_PATHS = (
    "src/BuildingBlocks/Platform.Auth",
    "src/BuildingBlocks/Platform.Keycloak",
    "src/BuildingBlocks/Platform.MultiTenancy",
    "src/BuildingBlocks/Platform.Persistence",
    "src/BuildingBlocks/Platform.Web",
    "src/Modules/",
    "src/Host/",
    "deploy/",
)

# Added to the prompts of a task with `rules: true`; the rules of the agents describe every other task.
RULES_IMPLEMENTER_NOTE = f"""
# Rules task

This task has `rules: true`. It may change `{RULES_FOLDER}`, which is forbidden for every other task, and nothing else.
It may not relax a rule or remove a test or fixture that proves one. After the gate, the tests and fixtures of the
last commit run against your rules, and each one must still pass.
"""
RULES_REVIEWER_NOTE = f"""
# Rules task

This task has `rules: true`: it may change `{RULES_FOLDER}`, but it may not relax a rule. The tests and fixtures of the
last commit pass with the new rules. Reject the change when a rule accepts something that it rejected before, when it
selects less code, or when a test or fixture that proves a rule is removed or weakened.
"""

LIMIT_EXIT_CODE = 2
STOP_EXIT_CODE = 130  # An immediate stop; the same code a shell reports for Ctrl+C.

# Locked while a run is active and holds its process id. It lives in the git directory: it is never committed
# or removed by `git clean`, and agents cannot write there, so they cannot choose which process gets a signal.
LOCK_NAME = "orchestrator.lock"

Agent = Callable[[Task, str], AgentResult]
Gate = Callable[[], GateResult]
RulesCheck = Callable[[], tuple[bool, list[str]]]
Clock = Callable[[], datetime]  # The current time, with its time zone.
Workers = tuple[Agent, Agent, Gate, RulesCheck, Clock]  # Implementer, reviewer (both reviews), gate, rules check.


class Outcome(enum.Enum):
    DONE = enum.auto()
    STOPPED = enum.auto()  # The task needs the owner: it is blocked or waits for an approval.
    SET_ASIDE = enum.auto()  # The task waits in git for the task that fixes its blocker.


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
    groups: set[str] = dataclasses.field(default_factory=set)  # Of the tasks worked on.

    def add(self, records: list[dict]) -> None:
        # A run without a readable answer has no usage numbers.
        self.turns += sum(record.get("num_turns", 0) for record in records)
        self.cost += sum(record.get("total_cost_usd", 0) for record in records)

    def line(self) -> str:
        return f"Run total: {self.tasks} tasks, {self.turns} turns, {self.cost:.4f} USD estimated"


class Cause(NamedTuple):
    path: str  # Relative to the repository.
    line: str  # The path and the text as the agent wrote them.


class ReviewKind(NamedTuple):
    role: str  # In the metrics and the inbox.
    step: str  # Of a rejection.
    rules: Path


class Failure(NamedTuple):
    step: str
    output: str
    attempts: int
    report: str = ""  # The last answer of the implementer; it often says what the owner must do.
    causes: tuple[Cause, ...] = ()  # The blockers outside the task that ended the retries.


class StopNow(BaseException):
    """The owner stopped the run at once; not an `Exception`, so that no handler on the way swallows it."""


class NotStarted(StopNow):
    """The stop came before the call, so there was no run to interrupt."""


class _Output:
    """A stream whose reader may be gone (a closed pipe or terminal); what is written to it is then dropped."""

    def __init__(self, stream: IO[str]) -> None:
        self._stream = stream

    def __getattr__(self, name: str) -> object:
        return getattr(self._stream, name)

    def write(self, text: str) -> int:
        try:
            return self._stream.write(text)
        except OSError:
            self._discard()
            return len(text)

    def flush(self) -> None:
        try:
            self._stream.flush()
        except OSError:
            self._discard()

    def _discard(self) -> None:
        # What is still buffered must go somewhere, or the flush at the end of Python changes the exit code to 120.
        with contextlib.suppress(OSError, ValueError), open(os.devnull, "wb") as devnull:
            os.dup2(devnull.fileno(), self._stream.fileno())


@contextlib.contextmanager
def _output_may_close() -> Iterator[None]:
    """No write to stdout or stderr raises, so a commit or an undo never depends on who reads them."""
    # A stream closed before the start (`2>&-`) is None, which `print` already skips.
    output, errors = (None if stream is None else _Output(stream) for stream in (sys.stdout, sys.stderr))
    with contextlib.redirect_stdout(output), contextlib.redirect_stderr(errors):
        try:
            yield
        finally:
            for stream in (output, errors):
                if stream is not None:
                    stream.flush()


def _announce(message: str) -> None:
    # A signal can arrive while the run prints, and a second write would raise inside the first one.
    with contextlib.suppress(OSError, RuntimeError):
        print(message, flush=True)


class Stop:
    """What the owner asked for; signal handlers set it while the run goes on.

    An immediate stop raises `StopNow` only out of a call wrapped by `interruptible`: an agent, the gate or a question.
    Anywhere else it is only remembered, so that a commit or an undo is never left half done.
    """

    def __init__(self) -> None:
        self.after_task = False
        self.now = False
        self._interrupted = False
        self._interruptible = False

    def after_current_task(self, *_: object) -> None:
        if not (self.after_task or self.now):
            self.after_task = True
            _announce("Stopping after the current task")

    def at_once(self, *_: object) -> None:
        # Only the first request raises: another one must not interrupt the cleanup.
        if self.now:
            return
        self.now = True
        _announce("Stopping at once")
        if self._interruptible:
            raise StopNow

    def interrupt(self, *_: object) -> None:
        """Handle Ctrl+C: the first one waits for the current task, the second one does not."""
        if self._interrupted:
            self.at_once()
        else:
            self._interrupted = True
            self.after_task = True
            _announce("Stopping after the current task; press Ctrl+C again to stop at once")

    def interruptible(self, call: Callable) -> Callable:
        def wrapped(*arguments):
            self._interruptible = True
            try:
                if self.now:
                    raise NotStarted
                return call(*arguments)
            finally:
                self._interruptible = False

        return wrapped


def _git(root: Path, *arguments: str, index: Path | None = None) -> str:
    """Run git, optionally with another index file than the one of the repository."""
    environment = os.environ | ({"GIT_INDEX_FILE": str(index)} if index else {})
    try:
        process = subprocess.run(
            ["git", *arguments],
            cwd=root,
            env=environment,
            capture_output=True,
            encoding="utf-8",
            errors="replace",
            # Ctrl+C must not kill a commit or an undo half way.
            start_new_session=True,
        )
    except OSError as error:
        raise OrchestratorError(f"cannot run git: {error}") from error
    if process.returncode != 0:
        # A merge reports its conflicts on stdout.
        raise OrchestratorError(f"git {arguments[0]} failed: {process.stderr.strip() or process.stdout.strip()}")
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
        and not backlog.is_allowed(targets.get(path, path), task.allowed_paths, task.rules)
    ]
    for name, content in expected.items():
        if _read(root / name) != content and not backlog.is_allowed(name, task.allowed_paths, task.rules):
            _restore(root / name, content)
            violations.append(f"{name} (already restored)")
    return violations


def _failure_name(task_id: str) -> str:
    return f"backlog/{task_id}.failure.md"


def _inbox_entries(root: Path) -> list[str]:
    content = _read(root / INBOX) or b""
    # Not `splitlines`: a JSON string can hold a line separator that it would split at.
    return [line for line in content.decode(errors="replace").split("\n") if line.strip()]


def _json_lines(rows: list[dict]) -> bytes:
    lines = "".join(json.dumps(row, ensure_ascii=False) + "\n" for row in rows)
    # An escape in the JSON of an agent can produce a character that UTF-8 cannot encode.
    return lines.encode(errors="replace")


def _append_bytes(name: str, added: bytes, root: Path) -> None:
    """Append whole lines to a file."""
    if not added:
        return
    content = _read(root / name) or b""
    if content and not content.endswith(b"\n"):
        content += b"\n"
    (root / name).write_bytes(content + added)


def _append(name: str, rows: list[dict], root: Path) -> None:
    """Append one JSON line per row to a file."""
    _append_bytes(name, _json_lines(rows), root)


def _store(task: Task, findings: list[dict[str, str]], root: Path) -> None:
    """Append one line per finding to the inbox."""
    _append(INBOX, [{"task": task.id, **finding} for finding in findings], root)


def _utc_now() -> datetime:
    return datetime.now(UTC)


def _timestamp(clock: Clock) -> str:
    return clock().astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")


def _timed_gate(run_gate: Gate, task: Task, attempt: int, records: list[dict], clock: Clock) -> GateResult:
    """Run the gate and add its metrics line, also when it does not end."""
    line = {"task": task.id, "role": efficiency.GATE_ROLE, "attempt": attempt, "started_at": _timestamp(clock)}

    def add(outcome: str, steps: Mapping[str, int]) -> None:
        records.append({**line, "ended_at": _timestamp(clock), "outcome": outcome, "steps": dict(steps)})

    try:
        result = run_gate()
    except NotStarted:
        raise
    except (StopNow, KeyboardInterrupt):
        add("interrupted", {})
        raise
    except Exception:
        add("error", {})
        raise
    add("passed" if result.passed else result.step, result.steps)
    return result


def _metered(
    agent: Agent,
    role: str,
    task: Task,
    attempt: int,
    model: str,
    effort: str,
    records: list[dict],
    findings: list[dict[str, str]],
    clock: Clock,
) -> Callable[[str], AgentResult]:
    """Return the agent as a function of the prompt that keeps the metrics line and the denials of its run.

    The line gets its `outcome` from `_settle`, except when the run did not end: then it is set here.
    Raises `UsageLimitReached` when the run hit the usage limit of the plan.
    """
    line = {"task": task.id, "role": role, "attempt": attempt, "model": agents.MODEL_IDS[model], "effort": effort}

    def call(prompt: str) -> AgentResult:
        started = _timestamp(clock)

        def add(usage: dict) -> None:
            records.append({**line, "started_at": started, "ended_at": _timestamp(clock), **usage})

        try:
            result = agent(task, prompt)
        except NotStarted:
            raise
        except StopNow:
            add({"outcome": "interrupted"})
            raise
        except Exception:
            add({"outcome": "error"})
            raise
        # A failed run has a line even without usage numbers.
        if result.metrics is not None or not result.completed:
            add(result.metrics or {})
        for denial in result.denials:
            text = f"The agent was denied the tool {denial['tool']}: {denial['target']}"
            _collect(findings, "orchestrator", [{"type": "process", "text": text, "path": ""}])
        if result.limit:
            _settle(records, "limit")
            raise UsageLimitReached(result.output)
        return result

    return call


def _settle(records: list[dict], outcome: str) -> None:
    """Give the outcome to the runs that do not have one yet."""
    for record in records:
        record.setdefault("outcome", outcome)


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


def _implementer_prompt(task: Task, feedback: str | None = None, previous_answer: str = "") -> str:
    prompt = agents.build_prompt(task, feedback, previous_answer)
    return prompt + RULES_IMPLEMENTER_NOTE if task.rules else prompt


def _review_prompt(task: Task, diff: str, rules: Path) -> str:
    prompt = agents.build_review_prompt(task, diff, rules)
    return prompt + RULES_REVIEWER_NOTE if task.rules else prompt


def _review_kinds(root: Path) -> list[ReviewKind]:
    """Return the reviews the changes need, in order; the changed files decide, not the author of the task."""
    kinds = [ReviewKind("reviewer", REVIEW_STEP, agents.REVIEWER_RULES)]
    if any(path.startswith(SECURITY_PATHS) for path in changed_files(root)):
        kinds.append(ReviewKind("security-reviewer", SECURITY_REVIEW_STEP, agents.SECURITY_REVIEWER_RULES))
    return kinds


def _implement(
    task: Task,
    implementer: Callable[[str], AgentResult],
    feedback: str | None,
    previous_answer: str,
    head: str,
    root: Path,
    attempt: int,
) -> tuple[Failure | None, str]:
    """Run the implementer once and return its answer; a failure here needs the owner."""
    result = implementer(_implementer_prompt(task, feedback, previous_answer))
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
    check_rules: RulesCheck,
    baseline: tuple[bytes, bytes | None, bytes | None],
    root: Path,
    attempt: int,
    findings: list[dict[str, str]],
    records: list[dict],
    clock: Clock,
) -> Failure | None:
    """Check the allowed paths, the inbox of a triage task, the gate and then the rules of a rules task."""
    if violations := _path_violations(task, root, *baseline):
        output = _limit(["Changed files outside `Allowed paths`:", *violations])
        return Failure("allowed paths", output, attempt)
    if task.triage and (entries := _inbox_entries(root)):
        header = f"{INBOX} still has {len(entries)} entries; turn each into a change task or discard it with a reason:"
        return Failure("inbox", _limit([header, *entries]), attempt)
    result = _timed_gate(run_gate, task, attempt, records, clock)
    _collect_flaky(findings, result)
    if not result.passed:
        return Failure(f"{GATE_STEP}{result.step}", result.output, attempt)
    if task.rules:
        passed, lines = check_rules()
        if not passed:
            return Failure(RULES_STEP, _limit(lines), attempt)
        print(f"{task.id}: {RULES_STEP}: {_limit(lines)}", flush=True)
    return None


def _blockers(task: Task, answer: str, root: Path) -> tuple[Cause, ...]:
    """Return the blockers of an answer that name a file outside `Allowed paths`.

    Another implementer run cannot fix these. A blocker without a file does not say that, so it is not one of them.
    """
    causes = []
    for finding in agents.parse_followups(answer):
        # Agents also write absolute paths, line ranges and columns, which must not put an allowed file outside.
        path = re.sub(r"(?::\d+(?:-\d+)?)+$", "", finding["path"].strip())
        path = path.removeprefix(f"{root}/").removeprefix("./")
        if finding["type"] == "blocker" and path and not backlog.is_allowed(path, task.allowed_paths, task.rules):
            causes.append(Cause(path, f"{finding['path']}: {finding['text']}"))
    return tuple(causes)


def _cause_list(causes: tuple[Cause, ...]) -> str:
    return "\n".join(f"- {cause.line}" for cause in causes)


def complete(
    task: Task,
    agent: Agent,
    reviewer: Agent,
    run_gate: Gate,
    check_rules: RulesCheck,
    clock: Clock,
    root: Path,
    findings: list[dict[str, str]],
    records: list[dict],
    resumed: str | None = None,
) -> Failure | None:
    """Repeat implementer, checks and reviews until all pass; return the last failure when they do not.

    With `resumed`, the last answer of the implementer of a blocked task, the first attempt runs no implementer:
    it checks and reviews the changes that are already in the working tree. `findings` then has those of the
    blocked task.
    A retry that changes nothing ends the loop: another one would fail in the same way. So does a failed gate
    when the implementer reported a blocker outside `Allowed paths`.
    What the agents report in any attempt is added to `findings`, and their usage to `records`.
    Raises `UsageLimitReached` when an agent hits the usage limit of the plan.
    """
    baseline = ((root / INDEX).read_bytes(), _read(root / INBOX), _read(root / METRICS))
    head = _git(root, "rev-parse", "HEAD")
    feedback = None
    failure = None
    report = resumed or ""
    review_only = False
    approvals: set[str] = set()  # Roles that approved the changes as they are now.
    runs = 0  # Of the implementer; a review-only attempt does not raise its model or effort.
    for attempt in range(1, MAX_ATTEMPTS + 1):
        check_only = resumed is not None and attempt == 1
        if review_only:
            model, effort = agents.REVIEWER_MODEL, agents.REVIEWER_EFFORT
        else:
            current = agents.implementer_task(task, runs, resumed is not None)
            model, effort = current.model, current.effort
        label = "no implementer" if check_only else f"{agents.MODEL_IDS[model]}, effort {effort}"
        print(f"{task.id}: attempt {attempt} of {MAX_ATTEMPTS} ({label})", flush=True)
        if check_only:
            # A failure file without findings was written before they were kept there.
            if not findings and agents.FOLLOWUPS_BLOCK.search(report):
                _collect(findings, "implementer", agents.parse_followups(report))
            failure = _check(task, run_gate, check_rules, baseline, root, attempt, findings, records, clock)
        elif not review_only:
            previous, before = failure, full_diff(root)
            approvals.clear()
            runs += 1
            # The agent reads the model and the effort from the task.
            implementer = _metered(agent, "implementer", current, attempt, model, effort, records, findings, clock)
            problem, answer = _implement(current, implementer, feedback, report, head, root, attempt)
            if problem:
                _settle(records, problem.step)
                return problem if problem.report else problem._replace(report=report)
            report = answer
            _collect(findings, "implementer", agents.parse_followups(report))
            stuck = previous is not None and full_diff(root) == before
            if stuck and previous.step in (REVIEW_STEP, SECURITY_REVIEW_STEP):
                _settle(records, previous.step)
                print(f"{task.id}: the retry changed nothing, stopping", flush=True)
                return previous._replace(attempts=attempt, report=report)
            # A gate failure can be flaky, so the gate runs again even without changes.
            failure = _check(task, run_gate, check_rules, baseline, root, attempt, findings, records, clock)
            _settle(records, failure.step if failure else "passed")
            # Only of an answer of this run: the owner may have fixed what the one of a resumed task reported.
            if failure and failure.step.startswith(GATE_STEP) and (causes := _blockers(task, report, root)):
                print(f"{task.id}: the cause is outside the task, stopping\n{_cause_list(causes)}", flush=True)
                return failure._replace(report=report, causes=causes)
            if failure and stuck:
                print(f"{task.id}: the retry changed nothing, stopping", flush=True)
                return failure._replace(report=report)

        if review_only or failure is None:
            model, effort = agents.REVIEWER_MODEL, agents.REVIEWER_EFFORT
            failure = None
            for kind in _review_kinds(root):
                # Only after an unreadable answer: the changes are still those that this reviewer approved.
                if kind.role in approvals:
                    continue
                review_run = _metered(reviewer, kind.role, task, attempt, model, effort, records, findings, clock)
                result = review_run(_review_prompt(task, full_diff(root), kind.rules))
                if not result.completed:
                    _settle(records, "agent")
                    return Failure(kind.role, result.output, attempt, report)
                review = agents.parse_review(result.output)
                _settle(records, "invalid" if review is None else "approved" if review.approved else "rejected")
                if review:
                    notes = [{"type": "review-note", "text": note, "path": ""} for note in review.notes]
                    _collect(findings, kind.role, notes)
                if review and review.approved:
                    print(f"{task.id}: {kind.step}: approved", flush=True)
                    approvals.add(kind.role)
                    continue
                # The implementer cannot fix an unreadable answer, so the next attempt only asks for a new review.
                review_only = review is None
                if review is None:
                    lines = [f"The {kind.role} did not answer with the expected JSON:", *result.output.splitlines()]
                else:
                    lines = [f"- {reason}" for reason in review.reasons] or [f"The {kind.role} gave no reasons"]
                failure = Failure(kind.step, _limit(lines), attempt)
                break
            if failure is None:
                return None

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


def _size_line(task: Task, root: Path) -> dict:
    """Return the metrics line with the size of the staged task changes."""
    excluded = (f":(exclude){name}" for name in (METRICS, INBOX))
    output = _git(root, "diff", "--cached", "--numstat", "--find-renames", "HEAD", "--", ".", *excluded)
    rows = [row.split("\t", 2) for row in output.split("\n") if row]
    # A binary file has "-" instead of its numbers.
    changed = sum(int(count) for added, deleted, _ in rows for count in (added, deleted) if count != "-")
    return {"task": task.id, "role": efficiency.COMMIT_ROLE, "files": len(rows), "changed_lines": changed}


def _commit(task: Task, root: Path) -> Failure | None:
    """Commit the task changes together with the status `done` and their size; nothing is pushed."""
    backlog.set_status(task.id, "done", root / "backlog")
    metrics = _read(root / METRICS)
    try:
        _git(root, "add", "--all")
        _append(METRICS, [_size_line(task, root)], root)
        _git(root, "add", "--", METRICS)
        _git(root, "commit", "--quiet", "-m", commit_message(task))
    except OrchestratorError as error:
        _git(root, "reset", "--quiet")
        _restore(root / METRICS, metrics)
        return Failure("commit", str(error), 1)
    print(f"{task.id}: committed", flush=True)
    return None


def _block(task: Task, failure: Failure, findings: list[dict[str, str]], root: Path) -> None:
    """Record the failure and the findings for the owner and `--resume`; the changes stay in the working tree."""
    report = root / _failure_name(task.id)
    text = f"# {task.id} failed\n\n- Step: {failure.step}\n- Attempts: {failure.attempts}\n"
    text += f"\n~~~\n{failure.output}\n~~~\n"
    if failure.causes:
        text += f"\n## Blocker\n\n{_cause_list(failure.causes)}\n"
    if failure.report:
        text += f"\n{REPORT_HEADING}\n\n{failure.report}\n"
    text += f"\n{FINDINGS_HEADING}\n\n"
    report.write_bytes(text.encode(errors="replace") + _json_lines(findings))
    backlog.set_status(task.id, "blocked", root / "backlog")
    print(f"{task.id}: blocked at {failure.step}, see {report.relative_to(root)}")


def _read_failure(content: bytes) -> tuple[str, list[dict[str, str]]]:
    """Return the last answer of the implementer and the findings that a failure file keeps."""
    text = content.decode(errors="replace")
    body, heading, section = text.rpartition(f"\n{FINDINGS_HEADING}\n")
    if not heading:
        body, section = text, ""
    findings = []
    # Not `splitlines`: a JSON string can hold a line separator that it would split at.
    for line in section.split("\n"):
        # The owner may edit the file; a line that is no longer JSON is left out.
        with contextlib.suppress(ValueError, RecursionError):
            if line.startswith("{"):
                findings.append(json.loads(line))
    return body.partition(f"\n{REPORT_HEADING}\n")[2].strip(), findings


def _with_findings(content: bytes, findings: list[dict[str, str]]) -> bytes:
    """Return the failure file with the findings that it does not have yet."""
    kept = _read_failure(content)[1]
    new = [finding for finding in findings if finding not in kept]
    if not new:
        return content
    if not content.endswith(b"\n"):
        content += b"\n"
    if f"\n{FINDINGS_HEADING}\n".encode() not in content:
        content += f"\n{FINDINGS_HEADING}\n\n".encode()
    return content + _json_lines(new)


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


def _discard_changes(root: Path) -> None:
    """Give the working tree the content of the last commit."""
    _git(root, "restore", "--source=HEAD", "--staged", "--worktree", "--", ".")
    _git(root, "clean", "--quiet", "-d", "--force")
    shutil.rmtree(root / PROPOSAL, ignore_errors=True)


def _pause(task: Task, root: Path) -> None:
    """Undo an attempt that the usage limit or the owner stopped, so that the task starts again from scratch."""
    _discard_changes(root)
    backlog.set_status(task.id, "todo", root / "backlog")


def _cause_paths(causes: tuple[Cause, ...]) -> list[str]:
    """Return the files of the blockers, each once, in the order of their first report."""
    return list(dict.fromkeys(cause.path for cause in causes))


def _fix_refusal(task: Task, causes: tuple[Cause, ...], fixed: set[str], root: Path) -> str:
    """Return why the blocker of a task waits for the owner, or an empty string when a task may fix it."""
    if task.fixes:
        return f"it is itself the fix of a blocker of {task.fixes}"
    if task.id in fixed:
        return "this run already fixed a blocker of it"
    # Its changes would conflict with the new entry of the index.
    if any(backlog.is_allowed(name, task.allowed_paths, task.rules) for name in (INDEX, INBOX, METRICS)):
        return "it changes the backlog"
    paths = _cause_paths(causes)
    if len(paths) > blocker.MAX_FILES:
        return f"the causes are in {len(paths)} files, more than {blocker.MAX_FILES}"
    if len({path.startswith(RULES_FOLDER) for path in paths}) > 1:
        return f"the causes are in {RULES_FOLDER} and outside it, and no task may change both"
    git = functools.partial(_git, root)
    return next((reason for path in paths if (reason := blocker.refusal(path, git))), "")


def _start_fix(task: Task, failure: Failure, fixed: set[str], root: Path) -> bool:
    """Set the changes of a blocked task aside and commit a new task that fixes its blocker.

    Returns False, with the working tree of the blocked task as it was, when the owner must fix it.
    """
    if reason := _fix_refusal(task, failure.causes, fixed, root):
        print(f"{task.id}: no automatic fix of the blocker: {reason}")
        return False
    git = functools.partial(_git, root)
    directory = root / "backlog"
    index = (root / INDEX).read_bytes()
    fix_id = backlog.next_change_id(directory)
    name = f"{backlog.CHANGES_EPIC}/{fix_id}-fix-blocker.md"
    paths = _cause_paths(failure.causes)
    text = blocker.task_text(
        fix_id, task.id, paths, [cause.line for cause in failure.causes], f"{failure.step}\n{failure.output}"
    )
    item = None
    try:
        # In git before anything else changes; the backlog files are not part of the task.
        item = blocker.save(task.id, fix_id, (INDEX, INBOX, METRICS), git)
        (directory / name).parent.mkdir(exist_ok=True)
        (directory / name).write_bytes(text.encode(errors="replace"))
        backlog.add_task(fix_id, name, directory)
        if problems := backlog.validate(directory):
            raise OrchestratorError("the backlog is invalid:\n" + "\n".join(problems))
        # Committed, so that the fix starts from a clean working tree, also in a later run.
        git("reset", "--quiet")
        git("add", "--", INDEX, f"backlog/{name}", *([METRICS] if (root / METRICS).is_file() else []))
        git("commit", "--quiet", "-m", f"chore(backlog): add {fix_id} to fix the blocker of {task.id}")
    except (OrchestratorError, backlog.BacklogError, OSError) as error:
        git("reset", "--quiet")
        (directory / name).unlink(missing_ok=True)
        _restore(root / INDEX, index)
        if item:
            blocker.drop(item, git)
        print(f"{task.id}: no automatic fix of the blocker: {error}")
        return False
    # Without its failure file, the working tree no longer counts as the complete changes of the task.
    (root / _failure_name(task.id)).unlink()
    _discard_changes(root)
    print(f"{task.id}: its changes are set aside in {item.reference}, {fix_id} fixes {', '.join(paths)} first", flush=True)
    return True


def _run_task(
    task: Task,
    agent: Agent,
    reviewer: Agent,
    run_gate: Gate,
    check_rules: RulesCheck,
    clock: Clock,
    root: Path,
    totals: Totals,
    fixed: set[str],
    resumed: str | None = None,
    kept: list[dict[str, str]] | None = None,
) -> Outcome:
    """Run one task to its commit, approval or block; `kept` has the findings of the blocked task it resumes.

    What this run finds is added to `kept`, so that the caller has it also when the run is interrupted.
    `fixed` has the tasks that already used their automatic fix of a blocker in this run.
    """
    backlog.set_status(task.id, "doing", root / "backlog")
    totals.groups.add(efficiency.group_of(task.id))
    findings = [] if kept is None else kept
    records: list[dict] = []
    # Read before the agents run: what they write to this ignored file is not checked, so it is discarded.
    pending = _read(root / PENDING_METRICS)
    try:
        failure = complete(task, agent, reviewer, run_gate, check_rules, clock, root, findings, records, resumed)
    except BaseException as error:
        # The runs stopped by the usage limit already have their outcome.
        _settle(records, "interrupted" if isinstance(error, StopNow | KeyboardInterrupt) else "error")
        _restore(root / PENDING_METRICS, pending)
        _append(PENDING_METRICS, records, root)
        # A resumed task keeps its changes: they are the work of an earlier run.
        if resumed is None and isinstance(error, UsageLimitReached | StopNow):
            _pause(task, root)
        raise
    finally:
        totals.add(records)
    # Part of the task commit, also when the task is blocked: the owner tunes with what a failure cost.
    _append_bytes(METRICS, (pending or b"") + _json_lines(records), root)
    (root / PENDING_METRICS).unlink(missing_ok=True)
    if failure is None:
        # Stored before the commit or the approval, so that the lines are part of the task commit.
        inbox = _read(root / INBOX)
        _store(task, findings, root)
        if _proposals(root):
            backlog.set_status(task.id, "approval", root / "backlog")
            print(f"{task.id}: needs your approval, run: python3 orchestrator/run.py --approve {task.id}")
            return Outcome.STOPPED
        if failure := _commit(task, root):
            _restore(root / INBOX, inbox)
    if failure is None:
        totals.tasks += 1
        return Outcome.DONE
    _block(task, failure, findings, root)
    if failure.causes and _start_fix(task, failure, fixed, root):
        return Outcome.SET_ASIDE
    blocked = {"task": task.id, "role": "orchestrator", "outcome": "blocked", "step": failure.step}
    _append(METRICS, [blocked], root)
    return Outcome.STOPPED


def _start(task: Task, workers: Workers, root: Path, totals: Totals, fixed: set[str]) -> Outcome:
    """Run a `todo` task; an attempt that the usage limit or the owner stops is undone."""
    try:
        return _run_task(task, *workers, root, totals, fixed)
    except UsageLimitReached as limit:
        print(f"{task.id}: plan usage limit reached, the attempt was undone and the task is todo again")
        print(limit)
        raise
    except StopNow:
        print(f"{task.id}: stopped, the attempt was undone and the task is todo again")
        raise


def _continue(task: Task, workers: Workers, root: Path, totals: Totals, fixed: set[str]) -> Outcome:
    """Run a blocked task on its changes in the working tree; they are kept when the usage limit or the owner stops it.

    The implementer runs only when the gate, the reviewer or the security reviewer still finds a problem.
    """
    # Checked here, because the implementer must not undo changes of the owner.
    index = (root / INDEX).read_bytes()
    if violations := _path_violations(task, root, index, _read(root / INBOX), _read(root / METRICS)):
        raise OrchestratorError(_limit(["changed files outside `Allowed paths`:", *violations]))
    failure_file = root / _failure_name(task.id)
    content = _read(failure_file)
    report, findings = _read_failure(content or b"")
    failure_file.unlink(missing_ok=True)
    try:
        return _run_task(task, *workers, root, totals, fixed, report, findings)
    except BaseException as error:
        # With the changes set aside, the working tree may be incomplete, and the file would say that it is not.
        if _set_aside_of(task.id, root) is None:
            # The changes of this run stay, so what it found must stay too.
            _restore(failure_file, None if content is None else _with_findings(content, findings))
        backlog.set_status(task.id, "blocked", root / "backlog")
        if isinstance(error, StopNow):
            print(f"{task.id}: stopped, the changes are kept and the task is still blocked")
        elif isinstance(error, UsageLimitReached):
            print(f"{task.id}: plan usage limit reached, the changes are kept and the task is still blocked")
            print(error)
        raise


def _set_aside_of(task_id: str, root: Path) -> blocker.SetAside | None:
    items = blocker.set_aside(functools.partial(_git, root))
    return next((item for item in items if item.task_id == task_id), None)


def _next_set_aside(root: Path) -> blocker.SetAside | None:
    """Return the first changes set aside that can be finished: the fix is done or can run."""
    statuses = {entry["id"]: entry["status"] for entry in backlog.load_index(root / "backlog")}
    for item in blocker.set_aside(functools.partial(_git, root)):
        if statuses.get(item.task_id) == "blocked" and statuses.get(item.fix_id) in ("todo", "done"):
            return item
    return None


def _record_blocked(item: blocker.SetAside, name: str, root: Path) -> None:
    """Append the `blocked` metrics line of a task that stays set aside to `name`, unless it has one.

    The task got none when it was set aside, because its fix could still finish it.
    """
    line = {"task": item.task_id, "role": "orchestrator", "outcome": "blocked", "step": "blocker fix"}
    line["fix"] = item.fix_id
    recorded = (_read(root / METRICS) or b"") + (_read(root / PENDING_METRICS) or b"")
    if _json_lines([line]) not in recorded:
        _append(name, [line], root)


def _finish_set_aside(
    item: blocker.SetAside,
    workers: Workers,
    root: Path,
    totals: Totals,
    fixed: set[str],
    halted: Callable[[], str],
) -> Outcome:
    """Run the fix a task waits for, unless it ran before, then put the changes of the task back and continue it.

    Needs a clean working tree. `SET_ASIDE`: the run was halted before the end, a later one can go on.
    """
    git = functools.partial(_git, root)
    fixed.add(item.task_id)
    entries = {entry["id"]: entry for entry in backlog.load_index(root / "backlog")}
    fix = entries.get(item.fix_id)
    if fix and fix["status"] == "todo":
        if halted():
            return Outcome.SET_ASIDE
        outcome = _start(backlog.load_task(root / "backlog" / fix["file"]), workers, root, totals, fixed)
        if outcome is not Outcome.DONE:
            # Not when the fix waits for an approval: it has not failed.
            statuses = {entry["id"]: entry["status"] for entry in backlog.load_index(root / "backlog")}
            if statuses.get(item.fix_id) == "blocked":
                _record_blocked(item, METRICS, root)
            return outcome
        if halted():
            return Outcome.SET_ASIDE
    task = _load_with_status(item.task_id, "blocked", "is not blocked", root)
    try:
        tree = blocker.merge(item, git)
    except OrchestratorError as error:
        print(f"{task.id}: cannot put its changes back on the last commit: {error}")
        print(f"To do it by hand: git cherry-pick --no-commit {item.reference}, solve the conflicts, git reset")
        # The working tree stays clean; the next task moves the line to the metrics.
        _record_blocked(item, PENDING_METRICS, root)
        return Outcome.STOPPED
    blocker.put_back(item, tree, _failure_name(task.id), root, git)
    print(f"{task.id}: its changes are back in the working tree", flush=True)
    return _continue(task, workers, root, totals, fixed)


def _print_set_aside(root: Path) -> None:
    """Say where the changes of each task set aside are and how to finish it."""
    items = blocker.set_aside(functools.partial(_git, root))
    # An index that cannot be read is already the error of the run; it is not read again without a need.
    statuses = {entry["id"]: entry["status"] for entry in backlog.load_index(root / "backlog")} if items else {}
    command = "python3 orchestrator/run.py --resume"
    changes = changed_files(root) if items else []
    # A failure file says that the changes are those of a blocked task, which must not be discarded.
    partial = bool(changes) and not any(path.endswith(".failure.md") for path in changes)
    for item in items:
        if statuses.get(item.task_id) != "blocked":
            print(f"{item.task_id}: old changes are in {item.reference}; to delete: git update-ref -d {item.reference}")
            continue
        print(f"{item.task_id}: its changes and its failure file are set aside in {item.reference}")
        if partial:
            print(
                "First discard the partial changes in the working tree (save any work of your own): "
                "git restore --source=HEAD --staged --worktree . and git clean -d --force"
            )
            print(f"The originals of {item.task_id} are in {item.reference}; then run: {command} {item.task_id}")
            continue
        match statuses.get(item.fix_id):
            case "todo":
                print(f"To finish {item.fix_id} and {item.task_id}, run: {command} {item.task_id}")
            case "blocked":
                print(f"{item.fix_id}, the fix of its blocker, is blocked with its changes in the working tree")
                print(f"To finish both, solve it and run: {command} {item.fix_id}, then {command} {item.task_id}")
            case _:
                print(f"To finish it, run: {command} {item.task_id}")


def _print_totals(totals: Totals, root: Path) -> None:
    """Print the run total and the efficiency of the groups worked on."""
    print(totals.line())
    try:
        if text := efficiency.summary(root / "backlog", totals.groups):
            print(text)
    except Exception as error:  # The report is information only: it never changes how the run ends.
        print(f"No efficiency report: {error}")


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


def _require_clean(root: Path) -> None:
    if changes := changed_files(root):
        raise OrchestratorError("the working tree is not clean:\n" + _limit(changes))


def _require_ready(root: Path) -> None:
    """Refuse an invalid backlog or agent rules that cannot be used, before any agent runs."""
    if problems := backlog.validate(root / "backlog"):
        raise OrchestratorError("the backlog is invalid:\n" + "\n".join(problems))
    if problems := agents.rules_problems():
        raise OrchestratorError("the rules of an agent cannot be used:\n" + "\n".join(problems))


def _halted(totals: Totals, stop: Stop, max_tasks: int | None, max_cost: float | None) -> str:
    """Return why no other task may start, or an empty string when one may."""
    if stop.after_task or stop.now:
        return "the owner asked for it"
    if max_tasks is not None and totals.tasks >= max_tasks:
        return f"{totals.tasks} tasks committed, the limit is {max_tasks}"
    if max_cost is not None and totals.cost >= max_cost:
        return f"{totals.cost:.4f} USD estimated, the limit is {max_cost:g}"
    return ""


def resume(
    task_id: str,
    agent: Agent,
    reviewer: Agent,
    run_gate: Gate,
    check_rules: RulesCheck,
    clock: Clock,
    root: Path,
    max_tasks: int | None,
    max_cost: float | None,
    stop: Stop,
) -> int:
    """Check, review and commit the changes of a blocked task, after the owner or a fix task removed the cause.

    The changes are in the working tree, or set aside until the fix of the blocker is done; that fix then runs first.
    """
    _require_ready(root)
    task = _load_with_status(task_id, "blocked", "is not blocked", root)
    item = _set_aside_of(task_id, root)
    if item and (root / _failure_name(task_id)).is_file():
        # The run ended before it cleaned the working tree, or the owner put the changes back.
        blocker.drop(item, functools.partial(_git, root))
        print(f"{task_id}: using the changes in the working tree; the copy set aside was {item.commit}")
        item = None
    workers = (agent, reviewer, run_gate, check_rules, clock)
    totals = Totals()
    fixed: set[str] = set()
    halted = functools.partial(_halted, totals, stop, max_tasks, max_cost)
    try:
        if item is None:
            outcome = _continue(task, workers, root, totals, fixed)
            if outcome is Outcome.SET_ASIDE:
                item = _set_aside_of(task_id, root)
        if item:
            _require_clean(root)
            outcome = _finish_set_aside(item, workers, root, totals, fixed, halted)
    except (StopNow, UsageLimitReached) as error:
        _print_totals(totals, root)
        return STOP_EXIT_CODE if isinstance(error, StopNow) else LIMIT_EXIT_CODE
    # Halted between the fix and the task: not a failure, as in `run`.
    if outcome is Outcome.SET_ASIDE:
        print(f"Stopping: {halted()}")
    _print_totals(totals, root)
    if stop.now:
        return STOP_EXIT_CODE
    return 1 if outcome is Outcome.STOPPED else 0


def approve(task_id: str, run_gate: Gate, clock: Clock, root: Path, confirm: Callable[[str], bool]) -> int:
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
    records: list[dict] = []
    pending = _read(root / PENDING_METRICS)
    try:
        result = _timed_gate(run_gate, task, 1, records, clock)
    except BaseException:
        _append(PENDING_METRICS, records, root)
        raise
    # Also of a failed gate; it is part of the commit of the approval that passes.
    _append_bytes(METRICS, (pending or b"") + _json_lines(records), root)
    (root / PENDING_METRICS).unlink(missing_ok=True)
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
    check_rules: RulesCheck,
    clock: Clock,
    root: Path,
    dry_run: bool,
    once: bool,
    max_tasks: int | None,
    max_cost: float | None,
    stop: Stop,
) -> int:
    """Run ready tasks in order; stop at the first one that needs the owner and keep its changes.

    Also stops after `max_tasks` committed tasks, and starts no task once the estimated spend reached `max_cost`
    or the owner asked to stop. With `once`, the fix of a blocker belongs to the task that it unblocks.
    Exit code 2: the usage limit of the plan was hit; the attempt is undone and the task is `todo` again.
    Exit code 130: the owner stopped at once; an unfinished attempt is undone in the same way.
    """
    succeeded = True
    workers = (agent, reviewer, run_gate, check_rules, clock)
    totals = Totals()
    fixed: set[str] = set()
    halted = functools.partial(_halted, totals, stop, max_tasks, max_cost)
    while succeeded:
        if not dry_run and (reason := halted()):
            print(f"Stopping: {reason}")
            break
        # Checked before every task, because a task may change the backlog.
        _require_ready(root)
        # A dry run changes nothing, so it also works with uncommitted changes.
        if not dry_run:
            _require_clean(root)

        # A task that an earlier run set aside is finished before another one starts.
        item = _next_set_aside(root)
        task = None if item else backlog.next_task(root / "backlog")
        if item is None and task is None:
            print("No task is ready")
            break
        if dry_run and item:
            print(f"Next task: {item.fix_id} unless it is done, then {item.task_id} with its changes set aside")
            return 0
        if dry_run:
            print(f"Next task: {task.id} {task.title} ({task.model})\n\n{_implementer_prompt(task)}", end="")
            return 0
        try:
            if task:
                outcome = _start(task, workers, root, totals, fixed)
                if outcome is Outcome.SET_ASIDE:
                    item = _set_aside_of(task.id, root)
            if item:
                outcome = _finish_set_aside(item, workers, root, totals, fixed, halted)
        except (StopNow, UsageLimitReached) as error:
            _print_totals(totals, root)
            return STOP_EXIT_CODE if isinstance(error, StopNow) else LIMIT_EXIT_CODE
        succeeded = outcome is not Outcome.STOPPED
        if once:
            break
    _print_summary(root)
    _print_totals(totals, root)
    if stop.now:
        return STOP_EXIT_CODE
    return 0 if succeeded else 1


def _lock_path(root: Path) -> Path:
    return root / _git(root, "rev-parse", "--git-path", LOCK_NAME).strip()


def _try_lock(file: IO[str]) -> bool:
    try:
        fcntl.flock(file, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        return False
    return True


@contextlib.contextmanager
def _locked(root: Path) -> Iterator[None]:
    """Be the only run of the repository; the system frees the lock when the process ends in any way."""
    with _lock_path(root).open("a+", encoding="ascii") as file:
        if not _try_lock(file):
            raise OrchestratorError("another run is active in this repository; end it with `run.py --stop`")
        file.truncate(0)
        file.write(str(os.getpid()))
        file.flush()
        try:
            yield
        finally:
            file.truncate(0)


@contextlib.contextmanager
def _signals(stop: Stop, ctrl_c: Callable[..., None]) -> Iterator[None]:
    handlers = {signal.SIGINT: ctrl_c, signal.SIGUSR1: stop.after_current_task, signal.SIGTERM: stop.at_once}
    # Sent when the terminal closes; `nohup` ignores it to let the run go on, which stays so.
    if signal.getsignal(signal.SIGHUP) != signal.SIG_IGN:
        handlers[signal.SIGHUP] = stop.at_once
    previous = {number: signal.signal(number, handler) for number, handler in handlers.items()}
    try:
        yield
    finally:
        for number, handler in previous.items():
            signal.signal(number, handler)


def request_stop(now: bool, root: Path) -> int:
    """Signal the active run of the repository; a free lock means that there is none, whatever the file says."""
    with _lock_path(root).open("a+", encoding="ascii") as file:
        if _try_lock(file):
            print("No run is active in this repository")
            return 1
        file.seek(0)
        content = file.read().strip()
    # 0 and negative numbers would signal whole process groups.
    if not content.isdecimal() or int(content) == 0:
        raise OrchestratorError("the active run has not written its process id yet, try again")
    try:
        os.kill(int(content), signal.SIGTERM if now else signal.SIGUSR1)
    except OSError as error:
        raise OrchestratorError(f"cannot signal the run (process {content}): {error}") from error
    print(f"Asked the run (process {content}) to stop {'at once' if now else 'after the current task'}")
    return 0


def _run_gate() -> GateResult:
    # In sessions of their own, the commands of the gate do not get the Ctrl+C that only asks to stop later.
    steps: dict[str, int] = {}
    result = gate.run_gate(gate.run_in_own_session, on_timed=steps.__setitem__)
    return result._replace(steps=steps)


@_output_may_close()
def main(
    arguments: list[str] | None = None,
    agent: Agent = agents.run_implementer,
    reviewer: Agent = agents.run_reviewer,
    run_gate: Gate = _run_gate,
    root: Path = REPOSITORY_ROOT,
    confirm: Callable[[str], bool] = _confirm,
    release: Callable[[], None] = lambda: None,
    limit_cpu: Callable[[int | None], None] = lambda _: None,
    prepare: Callable[[], None] = lambda: None,
    run_command: Runner = gate.run_in_own_session,
    clock: Clock = _utc_now,
) -> int:
    """`prepare` and `release` run before the first agent or gate and at the end, only in the run that holds the lock.

    `release` frees what a run leaves behind.
    `run_command` runs the commands of the rules check.
    `limit_cpu` receives the value of `--cpus`; it may start the process again, so it is called before anything else.
    """
    parser = argparse.ArgumentParser(description="Run backlog tasks with agents, one at a time.")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--dry-run", action="store_true", help="print the next task and its prompt, call no agent")
    modes.add_argument("--once", action="store_true", help="stop after one task")
    modes.add_argument("--approve", metavar="ID", help="review and apply the `.claude/` changes a task proposes")
    modes.add_argument(
        "--resume", metavar="ID", help="check, review and commit the changes a blocked task left in the working tree"
    )
    modes.add_argument("--stop", action="store_true", help="ask the active run to stop after its current task")
    parser.add_argument("--now", action="store_true", help="with --stop: stop at once and undo the current attempt")
    parser.add_argument("--max-tasks", type=int, metavar="N", help="stop after N committed tasks")
    parser.add_argument(
        "--max-cost", type=float, metavar="USD", help="start no new task once the estimated spend reached USD"
    )
    parser.add_argument(
        "--cpus", type=int, metavar="N", help="CPU threads the run may use (default: half of the available ones)"
    )
    options = parser.parse_args(arguments)
    if options.now and not options.stop:
        parser.error("--now needs --stop")
    if options.cpus is not None and options.cpus < 1:
        parser.error("--cpus must be at least 1")
    stop = Stop()
    limits = (options.max_tasks, options.max_cost)
    # Only its commands can be interrupted, so that a stop never leaves the temporary copy behind.
    check_rules = functools.partial(rules_check.check, root, stop.interruptible(run_command))
    try:
        if options.stop:
            return request_stop(options.now, root)
        # A dry run changes nothing, so it also works while a run is active.
        if options.dry_run:
            return run(agent, reviewer, run_gate, check_rules, clock, root, True, options.once, *limits, stop)
        limit_cpu(options.cpus)
        # An approval is one task, so there is nothing to finish first: Ctrl+C stops it at once.
        ctrl_c = stop.at_once if options.approve else stop.interrupt
        # The handlers come first: whoever reads the process id from the lock may signal it right away.
        with _signals(stop, ctrl_c), _locked(root):
            try:
                prepare()
                agent, reviewer, run_gate, confirm = map(stop.interruptible, (agent, reviewer, run_gate, confirm))
                if options.approve:
                    return approve(options.approve, run_gate, clock, root, confirm)
                try:
                    if options.resume:
                        return resume(options.resume, agent, reviewer, run_gate, check_rules, clock, root, *limits, stop)
                    return run(agent, reviewer, run_gate, check_rules, clock, root, False, options.once, *limits, stop)
                finally:
                    # However the run ended: the owner must know where the changes are.
                    _print_set_aside(root)
            finally:
                release()
    except StopNow:
        # Only from an approval: `run` and `resume` handle it themselves.
        print(f"Stopped; {options.approve} still needs approval, approve it again")
        return STOP_EXIT_CODE
    except (OrchestratorError, backlog.BacklogError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    # The compiler server outlives what started it. One from before the run is outside its CPU limit and would be
    # reused, so it is stopped first; the one of the run only costs memory once no task builds anymore.
    servers = gate.stop_build_servers
    sys.exit(main(prepare=servers, release=servers, limit_cpu=cpu_limit.apply))
