---
id: C-033
title: Stop a run without breaking its task
epic: changes
model: sonnet
effort: high
commit: feat(orchestrator)
depends_on: [E04-T013]
---
## Goal
A run over many tasks can only be limited when it starts (`--once`, `--max-tasks`). Ctrl+C leaves the task in `doing` with half-made changes, and the next run refuses to start. Let the owner stop a run at any time, after the current task or at once, so that a plain `run.py` continues later.
## Context (read only these)
- docs/agent-workflow.md (Orchestrator, Operational concerns)
- orchestrator/run.py
- orchestrator/agents.py (_execute, _stop, run_agent)
- orchestrator/gate.py (run_command, stop_build_servers)
- orchestrator/tests/test_run.py
- README.md
- .gitignore
## Allowed paths
- orchestrator/run.py
- orchestrator/agents.py
- orchestrator/gate.py
- orchestrator/tests/**
- docs/agent-workflow.md
- README.md
- .gitignore
## Notes
- Suggested design: the run holds a lock (`fcntl.flock`) on a file ignored by git that has its process id; `--stop` sends that process a signal. A free lock means that no run is active, so an old file never matters.
- Ctrl+C reaches the whole process group. The first one must not kill the `dotnet` commands of the gate, so they need their own session, and an immediate stop must end them as `_stop` does for agents.
## Acceptance criteria
- [ ] `run.py --stop` from another terminal: the current task goes on to its normal end (commit, approval or block), no other task starts, exit code as without the stop
- [ ] The first Ctrl+C does the same and prints that a second one stops at once
- [ ] A second Ctrl+C or `run.py --stop --now` ends the agent or the gate with all its child processes, undoes the attempt as the plan limit does, sets the task to `todo` and exits with code 130. The tree is clean and the next `run.py` starts the task again
- [ ] An immediate stop during `--resume` keeps the changes, the failure file and the status `blocked`
- [ ] An immediate stop while the task is being committed waits for the commit
- [ ] `--stop` without an active run says so and exits with code 1. A second run in the same repository is refused with a clear message
- [ ] `gate.py` started by hand still stops completely at the first Ctrl+C
- [ ] The row on stopping of "Operational concerns" and `README.md` describe the options; the open point that remains is the scheduled retry
- [ ] Tests cover each case with fake agents, and one with a real child process
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Scheduled retry after the plan limit
- Metrics of interrupted runs (C-025)
