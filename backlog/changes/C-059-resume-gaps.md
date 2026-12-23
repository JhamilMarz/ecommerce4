---
id: C-059
title: Close gaps of resume and set-aside tasks
epic: changes
model: sonnet
commit: fix(orchestrator)
depends_on: [E05-T011]
---
## Goal
In `orchestrator/run.py`: (1) a `--resume` that is stopped, limited or fails restores the old failure file, so its findings are lost while its changes stay; (2) a `--resume` halted after a blocker fix (limits, first Ctrl+C) exits 1 without a `Stopping:` line; (3) after a crash during a fix or `put_back`, the advice to `--resume` fails on a dirty tree; (4) a task whose fix fails or conflicts gets no `blocked` metrics line.
## Context (read only these)
- docs/agent-workflow.md (Orchestrator, Blocker fix)
- orchestrator/run.py
- orchestrator/blocker.py
## Allowed paths
- orchestrator/run.py
- orchestrator/blocker.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Acceptance criteria
- [ ] Findings of an interrupted resume are added to the restored failure file
- [ ] A halted resume prints `Stopping: <reason>` and exits as `run` does
- [ ] With a dirty tree the message says to discard the partial changes first and that the originals are in the reference
- [ ] A task left `blocked` after its fix failed or conflicted has exactly one `blocked` metrics line
- [ ] One test per case
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_*.py"
## Out of scope
- Running independent tasks while set-aside changes conflict
