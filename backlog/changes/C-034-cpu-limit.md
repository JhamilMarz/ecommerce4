---
id: C-034
title: Limit the CPU of a run
epic: changes
model: sonnet
effort: high
commit: perf(orchestrator)
depends_on: [C-033]
---
## Goal
Builds and tests of a run use every CPU thread, so the owner cannot work at the same time. Limit the whole run (agents, their commands and the gate) to half of the threads by default. Measured with a full rebuild and gate on 12 threads: 98 s without a limit and 20 s of them at 95 % CPU or more; 102 s and none with 6 threads; 129 s with 4.
## Context (read only these)
- docs/agent-workflow.md (Orchestrator, Operational concerns)
- orchestrator/run.py (main, module entry point)
- orchestrator/tests/test_run.py
- README.md
## Allowed paths
- orchestrator/run.py
- orchestrator/cpu_limit.py
- orchestrator/tests/**
- docs/agent-workflow.md
- README.md
## Notes
- With a systemd user session: `run.py` starts itself again once with `os.execvp` and `systemd-run --user --scope --quiet --slice=background.slice -p CPUQuota=<threads * 100>% ...`. A scope keeps process id, terminal, Ctrl+C and exit code; `background.slice` has less weight than the programs of the desktop. An environment variable marks the second start.
- Without it: `os.nice(10)` and `os.sched_setaffinity` with that number of threads (115 s in the same measurement); child processes inherit both.
- Containers belong to the Docker daemon, so the limit does not include them; they used about 0.4 threads on average.
## Acceptance criteria
- [ ] A normal run, `--resume` and `--approve` use at most half of the threads that the process may use, at least 1
- [ ] `--cpus N` changes the limit; a value below 1 is an error and one above the available threads uses all of them
- [ ] `--dry-run` and `--stop` apply no limit
- [ ] `systemd-run` missing or without a user session: the second method is used. When neither works, the run continues without a limit and prints one warning
- [ ] The start is repeated at most once, with the same arguments, also inside another scope
- [ ] The first output line says the number of threads and the method
- [ ] `--stop`, `--stop --now`, both Ctrl+C and the exit codes of C-033 work the same with the limit
- [ ] "Operational concerns" has a row for the CPU with the measured numbers, and `README.md` shows `--cpus`
- [ ] Tests replace the system calls; none needs systemd
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Memory limits, not measured yet
- Limits for containers, and for `dotnet` or `gate.py` started by hand
