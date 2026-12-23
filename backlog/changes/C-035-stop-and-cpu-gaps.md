---
id: C-035
title: Close the gaps of the stop and the CPU limit
epic: changes
model: sonnet
effort: high
commit: fix(orchestrator)
depends_on: [C-034]
---
## Goal
C-033 and C-034 left four known cases in which a run ends with a half-made task, fails without a reason or uses more CPU than its limit. Fix them before the long runs that follow.
## Context (read only these)
- docs/agent-workflow.md (Operational concerns)
- orchestrator/run.py
- orchestrator/gate.py (run_in_own_session, stop_group, stop_build_servers)
- orchestrator/checks.py (_candidate_files)
- orchestrator/tests/test_run.py
- orchestrator/tests/test_checks.py
- README.md
## Allowed paths
- orchestrator/run.py
- orchestrator/gate.py
- orchestrator/checks.py
- orchestrator/tests/**
- docs/agent-workflow.md
- README.md
## Notes
- Closing the terminal sends SIGHUP and then every write to it fails, so the undo of the attempt must not depend on `print`.
- `gate.py` started by hand keeps its behavior: Ctrl+C stops it completely.
## Acceptance criteria
- [ ] SIGHUP works like `--stop --now`: the agent or the gate ends with its child processes, the attempt is undone, the task is `todo`, the tree is clean and the exit code is 130. During `--resume` the changes, the failure file and the status `blocked` stay
- [ ] When the reader of the output is gone (`run.py | tee log` and Ctrl+C, or a closed terminal), no write to stdout or stderr raises: the current task goes on to its normal end and the exit code is the usual one
- [ ] A run, `--resume` and `--approve` shut down the .NET build servers once at the start, after they hold the lock and before the first agent or gate. `--dry-run` and `--stop` do not, and a failure of the shutdown does not stop the run
- [ ] `git ls-files` in `_candidate_files` runs in its own session, so a first Ctrl+C does not make it fall back to the walk that includes ignored files
- [ ] "Operational concerns" and `README.md` say what closing the terminal does, and that a build started by hand during a run can still leave a compiler server outside the CPU limit
- [ ] Tests cover each case; SIGHUP and the closed pipe use a real `run.py` process with a fake agent
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- An immediate stop in the instant a process is being started
- Restoring `.claude/` files after a stop during `--approve`
- Checking that systemd applies the CPU quota
- Builds without the shared compiler
