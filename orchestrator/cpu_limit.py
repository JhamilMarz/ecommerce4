"""Limit the CPU of a run or of a gate started by hand, so that the owner can work at the same time.

Design: docs/agent-workflow.md.
"""

import contextlib
import os
import subprocess
import sys

# Set only for the second start of the process, the one inside the systemd scope.
MARKER = "ORCHESTRATOR_CPU_SCOPE"
# Inherited by every child process of a limited one.
LIMITED = "ORCHESTRATOR_CPU_LIMITED"
PROBE_SECONDS = 10
NICENESS = 10


def apply(requested: int | None) -> None:
    """Limit this process and its children to `requested` threads, by default half of the ones it may use.

    With a systemd user session the process starts again inside a scope, and this call does not return.
    Containers belong to the Docker daemon, so the limit does not include them.
    """
    allowed = sorted(os.sched_getaffinity(0))
    total = len(allowed)
    threads = max(1, total // 2) if requested is None else min(requested, total)
    # Removed, so that a run started by a child process limits itself too.
    if os.environ.pop(MARKER, None):
        method = "systemd scope"
    else:
        _restart_in_scope(threads)
        try:
            os.sched_setaffinity(0, allowed[:threads])
        except OSError as error:
            print(f"Warning: no CPU limit, the run may use all {total} threads: {error}", flush=True)
            return
        # The priority only helps the other programs; the limit holds without it.
        with contextlib.suppress(OSError):
            os.nice(NICENESS)
        method = "CPU affinity and nice"
    os.environ[LIMITED] = "1"
    print(f"CPU limit: {threads} of {total} threads ({method})", flush=True)


def is_limited() -> bool:
    """Tell whether a parent process already applied a limit; another scope would replace it instead of adding to it."""
    return LIMITED in os.environ


def _restart_in_scope(threads: int) -> None:
    """Replace this process with the same command in a systemd scope; return when that is not possible.

    A scope keeps the process id, the terminal, Ctrl+C and the exit code.
    """
    scope = [
        "systemd-run", "--user", "--scope", "--quiet",
        # Less weight than the programs of the desktop.
        "--slice=background.slice",
        "-p", f"CPUQuota={threads * 100}%",
        "--",
    ]  # fmt: skip
    try:
        # Tried first: after the restart, a failure of `systemd-run` would end the run.
        probe = subprocess.run(
            [*scope, "true"],
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            timeout=PROBE_SECONDS,
        )
        if probe.returncode == 0:
            os.environ[MARKER] = "1"
            os.execvp(scope[0], [*scope, sys.executable, *sys.orig_argv[1:]])
    except (OSError, subprocess.TimeoutExpired):
        os.environ.pop(MARKER, None)
