---
id: C-069
title: Measure wall-clock time of agent runs and gate steps
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: []
---
## Goal
The metrics cannot show where the time of an epic goes: agent lines have no start time and the gate is not measured at all. On 2026-12-23 E05 took about 2 hours of a 10-hour day and nothing reported it. Record start and end times of every agent run and the duration of every gate step, and add time to the efficiency report, so that time per epic is a measure of ADR-0012 next to cost, rework and stops.
## Context (read only these)
- docs/agent-workflow.md (Orchestrator, Operational concerns: Metrics, Efficiency report)
- docs/adr/0012-context-engineering.md (Principles, item 5)
- orchestrator/run.py (metrics lines, `_run_gate`)
- orchestrator/gate.py (`run_gate`, `STEPS`)
- orchestrator/efficiency.py
- orchestrator/tests/test_efficiency.py
## Allowed paths
- orchestrator/run.py
- orchestrator/gate.py
- orchestrator/efficiency.py
- orchestrator/tests/**
- docs/agent-workflow.md
- docs/adr/0012-context-engineering.md
## Acceptance criteria
- [ ] Every agent metrics line has `started_at` and `ended_at` (UTC, ISO 8601, seconds), taken from an injected clock so tests are deterministic
- [ ] Every gate run under `run.py` adds one metrics line: `role` `gate`, `task`, `attempt`, `started_at`, `ended_at`, `outcome` (`passed` or the failed step) and `steps` (object of step name to duration in ms, only the steps that ran)
- [ ] `--resume` and `--approve` also store their gate line
- [ ] Older lines without these fields still load; `efficiency.py` skips them for time and says how many were skipped
- [ ] `efficiency.py` adds per group: wall-clock hours (first `started_at` to last `ended_at`), agent hours, gate hours, gate share of agent plus gate time, and median minutes per done task; `gate` lines never count as cost or rework
- [ ] ADR-0012 item 5 lists time per epic and gate share as measures; `docs/agent-workflow.md` describes the new fields
- [ ] Unit tests: time fields on agent and gate lines, gate line on a failed step, old lines skipped, report columns
## Verification
python3 -m unittest discover -s orchestrator/tests
## Out of scope
- Changed lines per task and size flags (C-070)
- Selecting tests by changed projects (C-072)
