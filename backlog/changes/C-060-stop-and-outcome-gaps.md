---
id: C-060
title: Close stop, output and outcome gaps
epic: changes
model: sonnet
commit: fix(orchestrator)
depends_on: [C-059]
---
## Goal
(1) An immediate stop while a child is spawned, or while `stop_group` runs after a timeout, can leave the child running (`agents.py`, `gate.py`). (2) `_output_may_close` wraps a `None` stdout/stderr (`2>&-`), and writing raises `AttributeError`. (3) `_run_task` records any unexpected error as `interrupted`, like an owner stop. (4) `efficiency.summary` with no groups still reads the files and can print "missing file".
## Context (read only these)
- docs/agent-workflow.md (Orchestrator, Operational concerns)
- orchestrator/run.py
- orchestrator/agents.py
- orchestrator/gate.py
- orchestrator/efficiency.py
## Allowed paths
- orchestrator/run.py
- orchestrator/agents.py
- orchestrator/gate.py
- orchestrator/efficiency.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Acceptance criteria
- [ ] A stop at spawn or during `stop_group` still ends the child group (SIGKILL if needed)
- [ ] A `None` stream stays unwrapped
- [ ] An unexpected error has the outcome `error`, documented; stop and limit keep theirs
- [ ] `summary` returns "" for empty groups without reading files
- [ ] One test per case
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_*.py"
## Out of scope
- Restoring `.claude/` files after a stopped `--approve` (approving again works)
