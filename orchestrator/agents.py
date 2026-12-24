"""Start Claude Code agents as separate processes with limited permissions."""

import dataclasses
import json
import os
import re
import subprocess
import tempfile
from pathlib import Path
from typing import NamedTuple

from backlog import EFFORTS, Task
from gate import DOTNET_ENVIRONMENT, signals_deferred, stop_group

REPOSITORY_ROOT = Path(__file__).resolve().parent.parent
IMPLEMENTER_RULES = REPOSITORY_ROOT / ".claude" / "agents" / "implementer.md"
REVIEWER_RULES = REPOSITORY_ROOT / ".claude" / "agents" / "reviewer.md"
SECURITY_REVIEWER_RULES = REPOSITORY_ROOT / ".claude" / "agents" / "security-reviewer.md"

TIMEOUT_SECONDS = 45 * 60
MAX_FAILURE_LINES = 20
MAX_TARGET_CHARS = 300

FOLLOWUP_TYPES = ("defect", "convention", "deferred", "doc-drift", "process", "blocker")
FOLLOWUPS_BLOCK = re.compile(r"^[ \t]*```[ \t]*followups[ \t\r]*\n(.*?)^[ \t]*```[ \t\r]*$", re.MULTILINE | re.DOTALL)
MAX_UNPARSED_LINES = 40
MAX_REPORT_LINES = 40  # Of the previous answer in the prompt of a retry.

# Set for agent processes only: interactive sessions have long pauses, where the one-hour cache is cheaper.
AGENT_ENVIRONMENT = {
    # Writing the one-hour cache costs 1.6 times more, and the requests of an agent are never that far apart.
    "CLAUDE_CODE_PROMPT_CACHE_TTL": "5m",
    # Agents use neither; both only make the start context bigger.
    "CLAUDE_CODE_DISABLE_BUNDLED_SKILLS": "1",
    "CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS": "1",
}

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
MODEL_IDS = {"opus": "claude-opus-5-6", "sonnet": "claude-sonnet-5-6", "haiku": "claude-haiku-5-5"}
DEFAULT_EFFORTS = {"opus": "high", "sonnet": "medium", "haiku": "medium"}
TRIAGE_EFFORT = "high"

# Stop an agent that loops. The budget is the estimate of the client at list price, not the subscription quota.
IMPLEMENTER_MAX_TURNS = 80
IMPLEMENTER_MAX_BUDGET_USD = 4
REVIEWER_MAX_TURNS = 25
REVIEWER_MAX_BUDGET_USD = 1


class ProcessResult(NamedTuple):
    completed: bool  # False when the process failed or exceeded its timeout.
    output: str


class AgentResult(NamedTuple):
    completed: bool  # False when the process failed, timed out or answered with an error.
    output: str  # The `result` field of the answer; on a failure, the problem and the last lines.
    metrics: dict | None = None  # Usage numbers of the run; None when the answer was not valid JSON.
    denials: tuple[dict[str, str], ...] = ()  # Distinct denied tool calls: `tool` and `target`.
    limit: bool = False  # The usage limit of the plan was hit; `output` has the message and the reset time.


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


def rules_problems() -> list[str]:
    """Return the agent files that cannot be used, so that a run finds out before it pays for an agent."""
    problems = []
    for path in (IMPLEMENTER_RULES, REVIEWER_RULES, SECURITY_REVIEWER_RULES):
        try:
            if not _read_rules(path):
                problems.append(f"{path}: the file has no rules")
        except FileNotFoundError:
            problems.append(f"{path}: the file is missing")
        except IndexError:
            problems.append(f"{path}: the front matter has no end")
        except (OSError, UnicodeDecodeError) as error:
            problems.append(f"{path}: cannot read the file: {error}")
    return problems


def _task_section(task: Task) -> str:
    return f"# Task\n\n{task.path.read_text(encoding='utf-8').strip()}"


def build_prompt(task: Task, failure: str | None = None, answer: str = "") -> str:
    """Join the agent rules, the task file and, on a retry, the previous failure and the end of the previous answer."""
    parts = [_read_rules(IMPLEMENTER_RULES), _task_section(task)]
    if failure:
        parts.append(f"# The previous attempt failed\n\n{failure}")
        # Without the findings: they are already collected, and the agent must not take them for its task.
        if lines := FOLLOWUPS_BLOCK.sub("", answer).strip().splitlines():
            report = "\n".join(lines[-MAX_REPORT_LINES:])
            parts.append(f"# Report of the previous attempt\n\n{report}")
    return "\n\n".join(parts) + "\n"


def build_review_prompt(task: Task, diff: str, rules: Path) -> str:
    """Join the rules of a reviewer, the task file and the diff."""
    return f"{_read_rules(rules)}\n\n{_task_section(task)}\n\n# Diff\n\n<diff>\n{diff.rstrip()}\n</diff>\n"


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


def implementer_task(task: Task, runs: int, resumed: bool) -> Task:
    """Return the task with the model and effort of its next implementer run, after `runs` earlier ones.

    A failure must not depend on the same small model: once a Haiku task failed (a retry or a resume),
    Sonnet runs it.
    """
    retry = runs
    if task.model == "haiku" and (runs or resumed):
        # Sonnet starts at its own default; only a higher effort of the task counts.
        default = implementer_effort(dataclasses.replace(task, model="sonnet", effort=None))
        effort = max(default, task.effort or default, key=EFFORTS.index)
        task = dataclasses.replace(task, model="sonnet", effort=effort)
        # Without a resume, the first of the earlier runs was the one of Haiku.
        retry = runs if resumed else runs - 1
    return dataclasses.replace(task, effort=implementer_effort(task, retry))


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
        "--output-format", "json",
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


def _execute(command: list[str], prompt: str, directory: Path, timeout: float) -> tuple[str | None, str]:
    """Run a command with the prompt as stdin; return the problem, if any, and the combined output."""
    # Files instead of pipes: a background process that keeps a pipe open would block the read.
    with tempfile.TemporaryFile() as stdin, tempfile.TemporaryFile() as stdout:
        stdin.write(prompt.encode())
        stdin.seek(0)
        problem = None
        process = None
        try:
            try:
                # A stop during the start is raised once `process` is set, so that the agent can be ended.
                with signals_deferred():
                    process = subprocess.Popen(
                        command,
                        cwd=directory,
                        # The .NET values are inherited by every dotnet command the agent runs.
                        env=os.environ | DOTNET_ENVIRONMENT | AGENT_ENVIRONMENT,
                        stdin=stdin,
                        stdout=stdout,
                        stderr=subprocess.STDOUT,
                        start_new_session=True,
                    )
                code = process.wait(timeout)
                if code != 0:
                    problem = f"The agent process failed with exit code {code}"
            except subprocess.TimeoutExpired:
                problem = f"The agent exceeded its timeout of {timeout:g} seconds"
                stop_group(process)
        except BaseException as error:
            # The agent has its own session, so Ctrl+C does not reach it.
            if process is not None:
                stop_group(process)
            elif isinstance(error, OSError):
                return f"Cannot run {command[0]}: {error}", ""
            raise
        stdout.seek(0)
        return problem, stdout.read().decode(errors="replace").strip()


def _failure(problem: str, output: str) -> str:
    return "\n".join([problem, *output.splitlines()[-MAX_FAILURE_LINES:]])


def run_process(
    command: list[str], prompt: str, directory: Path = REPOSITORY_ROOT, timeout: float = TIMEOUT_SECONDS
) -> ProcessResult:
    """Run a command with the prompt as stdin and capture its combined output."""
    problem, output = _execute(command, prompt, directory, timeout)
    if problem is None:
        return ProcessResult(True, output)
    return ProcessResult(False, _failure(problem, output))


def _number(value: object) -> int | float:
    return value if isinstance(value, int | float) and not isinstance(value, bool) else 0


def _denial(entry: object) -> dict[str, str]:
    """Name the tool and the command or path of a denied call."""
    entry = entry if isinstance(entry, dict) else {}
    arguments = entry.get("tool_input")
    arguments = arguments if isinstance(arguments, dict) else {}
    target = next((arguments[key] for key in ("command", "file_path", "path", "pattern") if arguments.get(key)), None)
    if target is None:
        target = json.dumps(arguments, ensure_ascii=False, sort_keys=True)
    return {"tool": str(entry.get("tool_name", "unknown")), "target": str(target)[:MAX_TARGET_CHARS]}


def is_usage_limit(data: dict, text: str) -> bool:
    """The plan usage limit stops an agent with an error answer; the message names the reset time."""
    if not data.get("is_error"):
        return False
    lowered = text.lower()
    return data.get("api_error_status") == 429 or ("hit your" in lowered and "limit" in lowered)


def parse_output(problem: str | None, output: str) -> AgentResult:
    """Read the JSON answer of `--output-format json`; without it the run is a failed agent, as before."""
    try:
        data = json.loads(output)
    except (ValueError, RecursionError):
        data = None
    if not isinstance(data, dict) or not ("result" in data or "is_error" in data):
        return AgentResult(False, _failure(problem or "The agent did not answer with valid JSON", output))
    text = data["result"] if isinstance(data.get("result"), str) else ""
    usage = data.get("usage") if isinstance(data.get("usage"), dict) else {}
    denials = data.get("permission_denials") if isinstance(data.get("permission_denials"), list) else []
    created = usage.get("cache_creation") if isinstance(usage.get("cache_creation"), dict) else {}
    metrics = {
        "is_error": bool(data.get("is_error")),
        "num_turns": _number(data.get("num_turns")),
        "duration_ms": _number(data.get("duration_ms")),
        "total_cost_usd": _number(data.get("total_cost_usd")),
        "input_tokens": _number(usage.get("input_tokens")),
        "output_tokens": _number(usage.get("output_tokens")),
        "cache_read_input_tokens": _number(usage.get("cache_read_input_tokens")),
        "cache_creation_input_tokens": _number(usage.get("cache_creation_input_tokens")),
        "cache_creation_1h_input_tokens": _number(created.get("ephemeral_1h_input_tokens")),
        "permission_denials": len(denials),
    }
    distinct = tuple({tuple(item.items()): item for item in map(_denial, denials)}.values())
    if is_usage_limit(data, text):
        return AgentResult(False, text, metrics, distinct, True)
    if problem is not None or metrics["is_error"]:
        return AgentResult(False, _failure(problem or "The agent reported an error", text), metrics, distinct)
    return AgentResult(True, text, metrics, distinct)


def run_agent(command: list[str], prompt: str) -> AgentResult:
    return parse_output(*_execute(command, prompt, REPOSITORY_ROOT, TIMEOUT_SECONDS))


def run_implementer(task: Task, prompt: str) -> AgentResult:
    return run_agent(build_command(task.model, implementer_effort(task)), prompt)


def run_reviewer(task: Task, prompt: str) -> AgentResult:
    """Run a reviewer; the normal and the security review differ only in the prompt."""
    return run_agent(build_review_command(), prompt)
