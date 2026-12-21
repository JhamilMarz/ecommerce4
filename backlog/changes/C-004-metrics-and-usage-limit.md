---
id: C-004
title: Agent metrics, usage-limit pause and run cap
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-003]
---
## Goal
Give the owner the numbers to tune models, effort and limits, and protect the Claude Pro plan quota. Agents run with `--output-format json`, which returns `result`, `is_error`, `api_error_status`, `num_turns`, `duration_ms`, `total_cost_usd`, `usage` and `permission_denials`. The orchestrator stores one metrics line per agent run, sends permission denials to the inbox, pauses cleanly when the plan limit is hit instead of blocking the task, and stops a run at a task count or estimated spend.
## Context (read only these)
- docs/agent-workflow.md (inbox, Operational concerns, Orchestrator)
- orchestrator/agents.py
- orchestrator/run.py
- orchestrator/tests/test_agents.py
- orchestrator/tests/test_run.py
## Allowed paths
- orchestrator/agents.py
- orchestrator/run.py
- orchestrator/tests/**
- docs/agent-workflow.md
- README.md
## Acceptance criteria
- [ ] Both agent commands use `--output-format json`; the answer text used everywhere (printing, followups, review parsing, failure reports) is the `result` field. Output that is not valid JSON is handled as today's failed agent, with its last lines
- [ ] One line per agent run is appended to `backlog/metrics.jsonl`: `task`, `role`, `attempt`, `model`, `effort`, `is_error`, `num_turns`, `duration_ms`, `total_cost_usd`, `input_tokens`, `output_tokens`, `cache_read_input_tokens`, `cache_creation_input_tokens`, `permission_denials` (count). The lines are part of the task commit; the path check never counts them as a violation
- [ ] Each distinct permission denial of a task becomes one inbox entry with `source` `orchestrator` and `type` `process`, naming the tool and the command or path
- [ ] When an agent stops because the plan usage limit was hit (an `is_error` answer whose text contains `hit your` and `limit`, or `api_error_status` 429), the run undoes the attempt (tracked files restored, new files removed, `backlog/proposal/` removed), sets the task back to `todo`, prints the limit message with its reset time and exits with code 2. No failure file, no retry
- [ ] `run.py --max-tasks N` stops after N committed tasks; `run.py --max-cost USD` does not start a new task once the estimated spend of this run reached the value. Both print the run total of tasks, turns and estimated USD at the end
- [ ] The rows usage limit, per-run cap, metrics and permission denials of "Operational concerns" say how they are handled now; README shows the two new options
- [ ] Unit tests cover JSON parsing and its fallback, metrics lines, denials to inbox, the usage-limit pause, and both run caps
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Reading the remaining plan quota: no documented way exists in print mode
- Dashboards or reports over the metrics
- Gate checks (C-005)
