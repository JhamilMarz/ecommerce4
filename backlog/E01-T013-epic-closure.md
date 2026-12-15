---
id: E01-T013
title: Close E01 and update commands
epic: E01
model: haiku
commit: docs(repo)
depends_on: [E01-T005, E01-T008, E01-T011, E01-T012]
---
## Goal
Make `CLAUDE.md` match what now exists. If the orchestrator completes this task by itself, that also proves the loop end to end.
## Context (read only these)
- CLAUDE.md
- README.md
- docs/agent-workflow.md (Orchestrator)
## Allowed paths
- CLAUDE.md
- README.md
- docs/agent-workflow.md
## Acceptance criteria
- [ ] `CLAUDE.md` commands section is no longer marked as planned, includes `python3 orchestrator/gate.py`, and uses `python3` (there is no `python` on the development machine)
- [ ] The "No code yet" line is removed; `CLAUDE.md` stays within 80 lines
- [ ] `README.md` has a short "Getting started": prerequisites, copy `deploy/.env.example`, start the dev stack, run the gate
- [ ] Every command in both files was run and works, except the orchestrator itself, which is checked with `--dry-run`
## Verification
python3 orchestrator/gate.py && wc -l CLAUDE.md
## Out of scope
- Decomposing E02
