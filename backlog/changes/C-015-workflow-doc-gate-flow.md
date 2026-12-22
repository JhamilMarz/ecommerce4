---
id: C-015
title: Workflow doc: gate flow with the context step
epic: changes
model: haiku
commit: docs(workflow)
depends_on: [E03-T011]
---
## Goal
The gate flow line in docs/agent-workflow.md (orchestrator section) still reads build, format, tests, coverage, orchestrator tests. Since C-005 the gate starts with the `context` step (size and secret checks). Make the line match `orchestrator/gate.py`.
## Context (read only these)
- docs/agent-workflow.md (Orchestrator)
- orchestrator/gate.py
## Allowed paths
- docs/agent-workflow.md
## Acceptance criteria
- [ ] The gate line lists the steps in the order `gate.py` runs them, with `context` first
- [ ] No other line of the doc changes
## Verification
python3 orchestrator/gate.py
## Out of scope
- Model ids (decision in docs/roadmap.md)
