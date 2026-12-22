---
id: C-026
title: Efficiency report from the metrics
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-025]
---
## Goal
Measure the efficiency of the flow per epic with a script instead of a document or an agent, so that it costs no tokens and never gets stale. Create `orchestrator/efficiency.py`, which reads `backlog/metrics.jsonl` and `backlog/index.json`, and define its measures in ADR-0012.
## Context (read only these)
- docs/adr/0012-context-engineering.md (Principles)
- docs/agent-workflow.md (Orchestrator, Operational concerns)
- docs/roadmap.md (Deferred decisions and their triggers)
- orchestrator/backlog.py (load_index)
- orchestrator/run.py (METRICS, Totals, run)
- backlog/changes/C-025-metrics-outcome.md
## Allowed paths
- orchestrator/efficiency.py
- orchestrator/run.py
- orchestrator/tests/**
- docs/adr/0012-context-engineering.md
- docs/agent-workflow.md
- docs/roadmap.md
- CLAUDE.md
## Notes
- Group by the id before the first `-`: `E04`, `E05`, `C`. Cost is `total_cost_usd`, an estimate at list price and not the plan quota: say so in the output.
- Rework is the cost of every run of a task after its first implementer run and its first reviewer run.
- Reference for the current data: E04 gives 1.30 USD per task, 17 % rework and 8 of 13 tasks at the first attempt.
## Acceptance criteria
- [ ] `python3 orchestrator/efficiency.py` prints one row per group: tasks `done` that have metrics, cost per such task, rework in %, tasks with exactly one implementer run, blocked count, and runs stopped by limit or interruption
- [ ] The cost per task includes the runs of tasks that are not `done`, so failed work is not hidden
- [ ] A group with lines without `outcome` shows `-` for the counts that need it, never 0
- [ ] Below the table: number and cost of failed runs per `outcome`, most expensive first
- [ ] `--group E04` prints one group; an unknown group, a missing file or an invalid line gives a clear message and exit code 1
- [ ] `run.py` prints the rows of the groups it worked on after the run total; a problem in the report never changes its exit code
- [ ] ADR-0012, principle on tokens, names the three measures: cost per finished task, rework share, stops that need the owner
- [ ] The roadmap trigger on token efficiency becomes: at the close of each epic, compare its row with the previous epic. `CLAUDE.md` lists the command, within 80 lines
- [ ] Tests use their own small data, not the real metrics file
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Charts, web pages and history files
- Limits that fail the gate because of cost
