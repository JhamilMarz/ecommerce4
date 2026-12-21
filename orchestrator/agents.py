"""Start Claude Code agents as separate processes with limited permissions."""

import json
import os
import re
import signal
import subprocess
import tempfile
from pathlib import Path
from typing import NamedTuple

from backlog import EFFORTS, Task

REPOSITORY_ROOT = Path(__file__).resolve().parent.parent
IMPLEMENTER_RULES = REPOSITORY_ROOT / ".claude" / "agents" / "implementer.md"
REVIEWER_RULES = REPOSITORY_ROOT / ".claude" / "agents" / "reviewer.md"

TIMEOUT_SECONDS = 45 * 60
STOP_SECONDS = 10
MAX_FAILURE_LINES = 20

FOLLOWUP_TYPES = ("defect", "convention", "deferred", "doc-drift", "process")
FOLLOWUPS_BLOCK = re.compile(r"^[ \t]*```[ \t]*followups[ \t\r]*\n(.*?)^[ \t]*```[ \t\r]*$", re.MULTILINE | re.DOTALL)
MAX_UNPARSED_LINES = 40

IMPLEMENTER_TOOLS = ("Read", "Glob", "Grep", "Edit", "Write", "Bash", "Skill")
# Edit and Write are not listed: `acceptEdits` allows them, but only inside the repository.
# Claude Code still denies writes to `.claude/`, and allow rules do not change that: the implementer
# proposes those files in `backlog/proposal/` and the owner applies them with `run.py --approve`.
IMPLEMENTER_ALLOWED = (
    "Read",
    "Glob",
    "Grep",
    "Skill",
    "Bash(dotnet *)",
    "Bash(docker compose -f deploy/docker-compose.yml *)",
    "Bash(python3 -m unittest *)",
    "Bash(python3 orchestrator/gate.py)",
    "Bash(python3 orchestrator/backlog.py validate)",
    "Bash(python3 orchestrator/run.py --dry-run)",
    "Bash(git status *)",
    "Bash(git diff *)",
    "Bash(git log *)",
    "Bash(git show *)",
    "Bash(git restore *)",
)
# Deny rules win over every allow rule, including those in settings files.
IMPLEMENTER_DENIED = ("Bash(git commit *)", "Bash(git push *)", "Bash(dotnet nuget push *)")

# Not the model of the task: a mechanical task still needs a careful review.
REVIEWER_MODEL = "sonnet"
REVIEWER_EFFORT = "high"
REVIEWER_TOOLS = ("Read", "Glob", "Grep")

# Pinned: an alias moves to a new version without notice.
MODEL_IDS = {"opus": "claude-opus-5-5", "sonnet": "claude-sonnet-5-5", "haiku": "claude-haiku-5-5"}
DEFAULT_EFFORTS = {"opus": "high", "sonnet": "medium", "haiku": "medium"}
TRIAGE_EFFORT = "high"

# Stop an agent that loops. The budget is the estimate of the client at list price, not the subscription quota.
IMPLEMENTER_MAX_TURNS = 80
IMPLEMENTER_MAX_BUDGET_USD = 4
REVIEWER_MAX_TURNS = 25
REVIEWER_MAX_BUDGET_USD = 1


class AgentResult(NamedTuple):
    completed: bool  # False when the process failed or exceeded its timeout.
    output: str


class Review(NamedTuple):
    approved: bool
    reasons: list[str]
    notes: list[str]  # Findings that do not justify a rejection.


def _is_texts(value: object) -> bool:
    return isinstance(value, list) and all(isinstance(item, str) for item in value)


def _read_rules(path: Path) -> str:
    """Return the text of an agent file without its front matter."""
    rules = path.read_text(encoding="utf-8")
    if rules.startswith("---\n"):
        rules = rules.split("\n---\n", 1)[1]
    return rules.strip()


def _task_section(task: Task) -> str:
    return f"# Task\n\n{task.path.read_text(encoding='utf-8').strip()}"


def build_prompt(task: Task, failure: str | None = None) -> str:
    """Join the agent rules, the task file and, on a retry, the previous failure."""
    parts = [_read_rules(IMPLEMENTER_RULES), _task_section(task)]
    if failure:
        parts.append(f"# The previous attempt failed\n\n{failure}")
    return "\n\n".join(parts) + "\n"


def build_review_prompt(task: Task, diff: str) -> str:
    """Join the reviewer rules, the task file and the diff."""
    return f"{_read_rules(REVIEWER_RULES)}\n\n{_task_section(task)}\n\n# Diff\n\n<diff>\n{diff.rstrip()}\n</diff>\n"


def parse_review(output: str) -> Review | None:
    """Read the JSON object that ends the answer; return None when there is no valid one."""
    # Models sometimes add a sentence before the JSON or a code fence around it.
    text = output.strip().removesuffix("```").rstrip()
    start = text.find("{")
    while start != -1:
        try:
            answer = json.loads(text[start:])
        except (ValueError, RecursionError):
            start = text.find("{", start + 1)
            continue
        approved, reasons, notes = answer.get("approved"), answer.get("reasons"), answer.get("notes", [])
        if isinstance(approved, bool) and _is_texts(reasons) and _is_texts(notes):
            return Review(approved, reasons, notes)
        return None
    return None


def _is_followup(entry: object) -> bool:
    return (
        isinstance(entry, dict)
        and entry.get("type") in FOLLOWUP_TYPES
        and isinstance(entry.get("text"), str)
        and isinstance(entry.get("path"), str | None)
    )


def parse_followups(output: str) -> list[dict[str, str]]:
    """Read the last `followups` block of an answer.

    Without a valid block, return one `unparsed` entry with the end of the answer, so that nothing is lost.
    """
    if blocks := FOLLOWUPS_BLOCK.findall(output):
        try:
            entries = json.loads(blocks[-1])
        except (ValueError, RecursionError):
            entries = None
        if isinstance(entries, list) and all(_is_followup(entry) for entry in entries):
            return [
                {"type": entry["type"], "text": entry["text"], "path": entry.get("path") or ""} for entry in entries
            ]
    tail = "\n".join(output.splitlines()[-MAX_UNPARSED_LINES:])
    return [{"type": "unparsed", "text": tail, "path": ""}]


def implementer_effort(task: Task, retry: int = 0) -> str:
    """Return the effort of the implementer: one level more for each retry, up to a cap."""
    base = task.effort or (TRIAGE_EFFORT if task.triage else DEFAULT_EFFORTS[task.model])
    start = EFFORTS.index(base)
    # A task that already starts above the cap keeps its effort.
    cap = max(start, EFFORTS.index("xhigh" if task.model == "opus" else "high"))
    return EFFORTS[min(start + retry, cap)]


def _base_command(
    model: str, effort: str, max_turns: int, max_budget_usd: float, permission_mode: str, tools: tuple[str, ...]
) -> list[str]:
    """The prompt goes to stdin, because the tool options accept any number of values."""
    return [
        "claude", "-p",
        "--model", MODEL_IDS[model],
        "--effort", effort,
        "--max-turns", str(max_turns),
        "--max-budget-usd", str(max_budget_usd),
        "--permission-mode", permission_mode,
        "--permission-prompts", "none",
        # Personal settings and MCP servers must not widen what an agent can do.
        "--setting-sources", "project",
        "--strict-mcp-config",
        "--tools", ",".join(tools),
    ]  # fmt: skip


def build_command(model: str, effort: str) -> list[str]:
    limits = (IMPLEMENTER_MAX_TURNS, IMPLEMENTER_MAX_BUDGET_USD)
    return [
        *_base_command(model, effort, *limits, "acceptEdits", IMPLEMENTER_TOOLS),
        "--allowedTools", *IMPLEMENTER_ALLOWED,
        "--disallowedTools", *IMPLEMENTER_DENIED,
    ]  # fmt: skip


def build_review_command() -> list[str]:
    limits = (REVIEWER_MAX_TURNS, REVIEWER_MAX_BUDGET_USD)
    command = _base_command(REVIEWER_MODEL, REVIEWER_EFFORT, *limits, "dontAsk", REVIEWER_TOOLS)
    return [*command, "--allowedTools", *REVIEWER_TOOLS]


def _stop(process: subprocess.Popen) -> None:
    """Stop the agent and the commands it started."""
    for signal_number in (signal.SIGTERM, signal.SIGKILL):
        try:
            os.killpg(process.pid, signal_number)
            process.wait(STOP_SECONDS)
        except ProcessLookupError:
            break
        except subprocess.TimeoutExpired:
            continue
    process.wait()


def run_process(
    command: list[str], prompt: str, directory: Path = REPOSITORY_ROOT, timeout: float = TIMEOUT_SECONDS
) -> AgentResult:
    """Run a command with the prompt as stdin and capture its combined output."""
    # Files instead of pipes: a background process that keeps a pipe open would block the read.
    with tempfile.TemporaryFile() as stdin, tempfile.TemporaryFile() as stdout:
        stdin.write(prompt.encode())
        stdin.seek(0)
        problem = None
        try:
            process = subprocess.Popen(
                command, cwd=directory, stdin=stdin, stdout=stdout, stderr=subprocess.STDOUT, start_new_session=True
            )
        except OSError as error:
            return AgentResult(False, f"Cannot run {command[0]}: {error}")
        try:
            code = process.wait(timeout)
            if code != 0:
                problem = f"The agent process failed with exit code {code}"
        except subprocess.TimeoutExpired:
            problem = f"The agent exceeded its timeout of {timeout:g} seconds"
            _stop(process)
        except BaseException:
            # The agent has its own session, so Ctrl+C does not reach it.
            _stop(process)
            raise
        stdout.seek(0)
        output = stdout.read().decode(errors="replace").strip()
    if problem is None:
        return AgentResult(True, output)
    return AgentResult(False, "\n".join([problem, *output.splitlines()[-MAX_FAILURE_LINES:]]))


def run_implementer(task: Task, prompt: str) -> AgentResult:
    return run_process(build_command(task.model, implementer_effort(task)), prompt)


def run_reviewer(task: Task, prompt: str) -> AgentResult:
    return run_process(build_review_command(), prompt)
