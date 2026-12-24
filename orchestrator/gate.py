"""Run every check a commit must pass, stopping at the first failure.

Usage: python3 orchestrator/gate.py [--cpus N]
"""

import argparse
import contextlib
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import threading
import time
from collections.abc import Callable, Iterable, Iterator, Mapping
from pathlib import Path
from types import MappingProxyType
from typing import NamedTuple

import asvs
import checks
import coverage_check
import cpu_limit
import packages_check

REPOSITORY_ROOT = Path(__file__).resolve().parent.parent
SOLUTION = "Platform.slnx"
RESULTS_DIRECTORY = "TestResults"

# Reused MSBuild nodes outlive the command and pile up across runs; Directory.Build.rsp
# covers builds, this also covers tools that start MSBuild without the response file.
DOTNET_ENVIRONMENT = {"MSBUILDDISABLENODEREUSE": "1", "DOTNET_CLI_TELEMETRY_OPTOUT": "1"}

STOP_SECONDS = 10
MAX_LINES = 60
MAX_LINES_PER_TEST = 15
FALLBACK_LINES = 20
# More failed tests than this are a real problem, not a flaky test, so they are not run again.
MAX_RERUN_TESTS = 3

# Receives a command and its working directory; returns the exit code and the combined output.
Runner = Callable[[list[str], Path], tuple[int, str]]


class GateResult(NamedTuple):
    passed: bool
    step: str | None  # The failed step; None when every step passed.
    output: str
    flaky: tuple[str, ...] = ()  # Tests that failed and then passed when they ran again.
    steps: Mapping[str, int] = MappingProxyType({})  # Duration in ms of the steps that ran; set by `run.py`.


@contextlib.contextmanager
def signals_deferred() -> Iterator[None]:
    """Run a block that no signal handler interrupts; the signals that arrived are raised again after it.

    Not with a signal mask, which the processes started in the block would inherit.
    """
    received: list[int] = []
    handlers = {}
    try:
        # Only the main thread gets signals and may change their handlers.
        if threading.current_thread() is threading.main_thread():
            for number in (signal.SIGINT, signal.SIGTERM, signal.SIGHUP):
                handler = signal.getsignal(number)
                # An ignored signal stays ignored, also by the processes started here.
                if callable(handler):
                    handlers[number] = handler
                    signal.signal(number, lambda received_number, _: received.append(received_number))
        yield
    finally:
        for number, handler in handlers.items():
            signal.signal(number, handler)
        for number in received:
            signal.raise_signal(number)


def stop_group(process: subprocess.Popen) -> None:
    """Stop a process that leads its own session, together with the commands it started."""
    # A stop of the owner waits: it must not leave a process that ignores SIGTERM running.
    with signals_deferred():
        for signal_number in (signal.SIGTERM, signal.SIGKILL):
            try:
                os.killpg(process.pid, signal_number)
                process.wait(STOP_SECONDS)
            except ProcessLookupError:
                break
            except subprocess.TimeoutExpired:
                continue
        process.wait()


def _command_environment() -> dict[str, str]:
    # The trimming below depends on English output.
    return os.environ | DOTNET_ENVIRONMENT | {"DOTNET_CLI_UI_LANGUAGE": "en"}


def run_in_own_session(command: list[str], directory: Path) -> tuple[int, str]:
    """Like `run_command`, for `run.py`: Ctrl+C does not reach the command, an exception ends it with its children."""
    # A file instead of a pipe: a process that keeps a pipe open would block the read.
    with tempfile.TemporaryFile() as output:
        process = None
        try:
            # A stop during the start is raised once `process` is set, so that the command can be ended.
            with signals_deferred():
                process = subprocess.Popen(
                    command,
                    cwd=directory,
                    env=_command_environment(),
                    stdin=subprocess.DEVNULL,
                    stdout=output,
                    stderr=subprocess.STDOUT,
                    start_new_session=True,
                )
            code = process.wait()
        except BaseException as error:
            if process is not None:
                stop_group(process)
            elif isinstance(error, OSError):
                return 127, f"Cannot run {command[0]}: {error}"
            raise
        output.seek(0)
        return code, output.read().decode(errors="replace")


def run_command(command: list[str], directory: Path) -> tuple[int, str]:
    """Run a command in the process group of the caller, so that Ctrl+C on `gate.py` stops it too."""
    try:
        process = subprocess.run(
            command,
            cwd=directory,
            env=_command_environment(),
            stdin=subprocess.DEVNULL,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            encoding="utf-8",
            errors="replace",
        )
    except OSError as error:
        return 127, f"Cannot run {command[0]}: {error}"
    return process.returncode, process.stdout


DIAGNOSTIC = re.compile(r"(^|: )(error|warning)\b", re.IGNORECASE)
PROJECT_SUFFIX = re.compile(r"\s+\[[^\[\]]+\.(?:\w*proj|slnx?)\]$")
FAILED_TEST = re.compile(r"^\s+Failed \S.* \[[^\]]+\]$")
FAILED_TEST_METHOD = re.compile(r"^\s+Failed ([\w.+]+)(?:\(.*\))? \[[^\]]+\]$")
TEST_SECTION_END = re.compile(r"^(\s+Standard (Output|Error) Messages:|(Failed|Passed|Skipped)!\s+-|\[xUnit\.net )")
SOURCE_FRAME = re.compile(r"^\s*at .+ in .+:line \d+$")
TEST_RUN_ERROR = re.compile(r"\[FATAL ERROR\]|^No test is available in|test run was aborted|Test host process crashed")


def _unique(lines: Iterable[str]) -> list[str]:
    return list(dict.fromkeys(lines))


def _last_lines(output: str) -> list[str]:
    """Used when nothing is recognized, so that a failure is never silent."""
    return _unique(line.rstrip() for line in output.splitlines() if line.strip())[-FALLBACK_LINES:]


def trim_diagnostics(output: str) -> list[str]:
    """Keep compiler, NuGet and formatter diagnostics; MSBuild prints each one twice."""
    diagnostics = (
        PROJECT_SUFFIX.sub("", line.strip()) for line in output.splitlines() if DIAGNOSTIC.search(line)
    )
    return _unique(diagnostics) or _last_lines(output)


def trim_tests(output: str) -> list[str]:
    """Keep the name, message and first source location of each failed test."""
    tests: list[list[str]] = []
    run_errors: list[str] = []
    section = None
    for line in output.splitlines():
        if FAILED_TEST.match(line):
            tests.append([line.strip()])
            section = "header"
        elif TEST_RUN_ERROR.search(line) and section != "message":
            run_errors.append(line.strip())
        elif TEST_SECTION_END.match(line):
            section = None
        elif section and line.strip() == "Error Message:":
            section = "message"
        elif section and line.strip() == "Stack Trace:":
            section = "stack"
        elif section == "message" and line.strip():
            if len(tests[-1]) < MAX_LINES_PER_TEST:
                tests[-1].append(f"  {line.rstrip()}")
        elif section == "stack" and SOURCE_FRAME.match(line):
            tests[-1].append(f"    {line.strip()}")
            section = None
    lines = _unique(run_errors) + [line for test in tests for line in test]
    return lines or trim_diagnostics(output)


def trim_unittest(output: str) -> list[str]:
    """Drop the progress dots, separators and blank lines of a unittest run."""
    _, separator, failures = output.partition("\n" + "=" * 70 + "\n")
    if not separator:
        return _last_lines(output)
    return [line.rstrip() for line in failures.splitlines() if line.strip() and not re.fullmatch(r"[=-]{70}", line)]


def _limit(lines: list[str], maximum: int) -> list[str]:
    if len(lines) <= maximum:
        return lines
    kept = lines[: maximum - 1]
    return [*kept, f"... {len(lines) - len(kept)} more lines"]


def _command_step(command: list[str], trim: Callable[[str], list[str]]):
    def run(runner: Runner, root: Path) -> tuple[bool, list[str]]:
        code, output = runner(command, root)
        return code == 0, [] if code == 0 else trim(output)

    return run


def _rerun_filter(output: str) -> tuple[list[str], str] | None:
    """Return the failed test methods and the filter that selects them; None when running them again makes no sense."""
    lines = output.splitlines()
    failed = [line for line in lines if FAILED_TEST.match(line)]
    matches = [FAILED_TEST_METHOD.match(line) for line in failed]
    methods = _unique(match[1] for match in matches if match)
    if not methods or None in matches or len(methods) > MAX_RERUN_TESTS:
        return None
    if any(TEST_RUN_ERROR.search(line) for line in lines):
        return None
    return methods, "|".join(f"FullyQualifiedName={method}" for method in methods)


def _run_tests(runner: Runner, root: Path) -> tuple[bool, list[str]]:
    """Run the tests, and the failed ones once more; when it passes, the lines are the names of the flaky tests."""
    results = root / RESULTS_DIRECTORY
    # Each run writes to a new subfolder, so old reports would be merged with the new ones.
    if results.exists():
        shutil.rmtree(results)
    command = [
        "dotnet", "test", SOLUTION, "--no-build", "--nologo",
        "--filter", "Category!=E2E",
        "--collect", "XPlat Code Coverage",
        "--results-directory", str(results),
    ]  # fmt: skip
    code, output = runner(command, root)
    if code == 0:
        return True, []
    if rerun := _rerun_filter(output):
        methods, selection = rerun
        # Without coverage: the first run already wrote the reports of every test project.
        code, _ = runner(["dotnet", "test", SOLUTION, "--no-build", "--nologo", "--filter", selection], root)
        if code == 0:
            return True, methods
    return False, trim_tests(output)


def _check_coverage(_: Runner, root: Path) -> tuple[bool, list[str]]:
    passed, report = coverage_check.check(root / RESULTS_DIRECTORY, root)
    return passed, report.splitlines()


def _check_context(_: Runner, root: Path) -> tuple[bool, list[str]]:
    # One step: all are cheap file checks that fail before the build starts.
    for check in (checks.check_context, checks.check_secrets, asvs.check):
        passed, findings = check(root)
        if not passed:
            return False, findings
    return True, []


def _check_packages(runner: Runner, root: Path) -> tuple[bool, list[str]]:
    passed, lines = packages_check.check(runner, root, bool(os.environ.get("CI")))
    if passed:
        for line in lines:
            print(f"packages: {line}", flush=True)
    return passed, lines


STEPS = (
    ("context", _check_context),
    ("build", _command_step(["dotnet", "build", SOLUTION, "--nologo", "-warnaserror"], trim_diagnostics)),
    # After the build: it reads what the restore resolved.
    ("packages", _check_packages),
    ("format", _command_step(["dotnet", "format", SOLUTION, "--verify-no-changes", "--no-restore"], trim_diagnostics)),
    # The solution includes the architecture tests, so they have no step of their own.
    ("tests", _run_tests),
    ("coverage", _check_coverage),
    (
        "orchestrator tests",
        _command_step([sys.executable, "-m", "unittest", "discover", "-s", "orchestrator/tests"], trim_unittest),
    ),
)

# Leaves room for the lines of the CPU limit and of the packages step, and for the step lines,
# so that everything printed fits in MAX_LINES.
MAX_OUTPUT_LINES = MAX_LINES - 2 - len(STEPS) - MAX_RERUN_TESTS


def run_gate(
    runner: Runner = run_command,
    root: Path = REPOSITORY_ROOT,
    on_passed: Callable[[str], None] = lambda step: None,
    on_timed: Callable[[str, int], None] = lambda step, milliseconds: None,
    timer: Callable[[], float] = time.monotonic,
) -> GateResult:
    """Run the steps in order; return the first failed one with its trimmed output."""
    flaky: tuple[str, ...] = ()
    for step, run in STEPS:
        started = timer()
        passed, lines = run(runner, root)
        on_timed(step, round((timer() - started) * 1000))
        if passed and run is _run_tests:
            flaky = tuple(lines)
        if not passed:
            # Repository-relative paths are shorter and match the paths used in tasks.
            relative = [line.replace(f"{root}{os.sep}", "") for line in lines]
            return GateResult(False, step, "\n".join(_limit(relative, MAX_OUTPUT_LINES)), flaky)
        on_passed(step)
    return GateResult(True, None, "", flaky)


def stop_build_servers() -> None:
    """Stop the compiler server and any MSBuild node still running; they only cost memory between runs."""
    try:
        subprocess.run(
            ["dotnet", "build-server", "shutdown"],
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            timeout=60,
            # A Ctrl+C that only asks `run.py` to stop later must not interrupt the shutdown.
            start_new_session=True,
        )
    except (OSError, subprocess.TimeoutExpired):
        pass


def limit_cpu(requested: int | None) -> None:
    """Limit a gate started by hand like a run; one started by an agent already has the limit of its run."""
    if cpu_limit.is_limited():
        return
    # Nobody works at a CI runner, so only an explicit value limits it.
    if requested is None and os.environ.get("CI"):
        return
    cpu_limit.apply(requested)
    # A compiler server from an earlier build is outside the limit and would be reused.
    stop_build_servers()


def main(arguments: list[str] | None = None, limit_cpu: Callable[[int | None], None] = lambda _: None) -> int:
    """`limit_cpu` receives the value of `--cpus`; it may start the process again, so it is called before the steps."""
    parser = argparse.ArgumentParser(description="Run every check a commit must pass.")
    parser.add_argument(
        "--cpus", type=int, metavar="N", help="CPU threads the gate may use (default: half of the available ones)"
    )
    options = parser.parse_args(arguments)
    if options.cpus is not None and options.cpus < 1:
        parser.error("--cpus must be at least 1")
    limit_cpu(options.cpus)
    result = run_gate(on_passed=lambda step: print(f"{step}: ok", flush=True))
    for test in result.flaky:
        print(f"flaky test, it failed once and then passed: {test}")
    if not result.passed:
        print(f"{result.step}: FAILED")
        print(result.output)
    return 0 if result.passed else 1


if __name__ == "__main__":
    sys.exit(main(limit_cpu=limit_cpu))
