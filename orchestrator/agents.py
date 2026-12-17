"""Start Claude Code agents as separate processes with limited permissions."""

import os
import signal
import subprocess
import tempfile
from pathlib import Path
from typing import NamedTuple

from backlog import Task

REPOSITORY_ROOT = Path(__file__).resolve().parent.parent
IMPLEMENTER_RULES = REPOSITORY_ROOT / ".claude" / "agents" / "implementer.md"

TIMEOUT_SECONDS = 45 * 60
STOP_SECONDS = 10
MAX_FAILURE_LINES = 20

IMPLEMENTER_TOOLS = ("Read", "Glob", "Grep", "Edit", "Write", "Bash", "Skill")
# Edit and Write are not listed: `acceptEdits` allows them, but only inside the repository.
# Claude Code still denies writes to `.claude/`, and allow rules do not change that.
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


class AgentResult(NamedTuple):
    completed: bool  # False when the process failed or exceeded its timeout.
    output: str


def build_prompt(task: Task, failure: str | None = None) -> str:
    """Join the agent rules, the task file and, on a retry, the previous failure."""
    rules = IMPLEMENTER_RULES.read_text(encoding="utf-8")
    if rules.startswith("---\n"):
        rules = rules.split("\n---\n", 1)[1]
    parts = [rules.strip(), f"# Task\n\n{task.path.read_text(encoding='utf-8').strip()}"]
    if failure:
        parts.append(f"# The previous attempt failed\n\n{failure}")
    return "\n\n".join(parts) + "\n"


def build_command(model: str) -> list[str]:
    """The prompt goes to stdin, because the tool options accept any number of values."""
    return [
        "claude", "-p",
        "--model", model,
        "--permission-mode", "acceptEdits",
        "--permission-prompts", "none",
        # Personal settings and MCP servers must not widen what an agent can do.
        "--setting-sources", "project",
        "--strict-mcp-config",
        "--tools", ",".join(IMPLEMENTER_TOOLS),
        "--allowedTools", *IMPLEMENTER_ALLOWED,
        "--disallowedTools", *IMPLEMENTER_DENIED,
    ]  # fmt: skip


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
    return run_process(build_command(task.model), prompt)
