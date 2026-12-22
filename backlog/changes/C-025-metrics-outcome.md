---
id: C-025
title: Outcome of every agent run in the metrics
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [E04-T013]
---
## Goal
`backlog/metrics.jsonl` has the usage of each agent run but not its result, so the cost of retries and stops cannot be explained from the file. Runs stopped by the plan limit or by Ctrl+C are lost completely. Record the outcome of every run, blocked tasks and interrupted runs, as the base of the efficiency report (C-026).
## Context (read only these)
- docs/agent-workflow.md (Orchestrator, Operational concerns)
- orchestrator/run.py
- orchestrator/agents.py (parse_output, AgentResult)
- orchestrator/tests/test_run.py
- orchestrator/tests/test_agents.py
- .gitignore
## Allowed paths
- orchestrator/run.py
- orchestrator/agents.py
- orchestrator/tests/**
- docs/agent-workflow.md
- .gitignore
## Notes
- The tree must be clean before the next task, so lines of an undone or interrupted attempt cannot go to `backlog/metrics.jsonl`. Keep them in `backlog/.metrics-pending.jsonl`, ignored by git, and move them to `backlog/metrics.jsonl` with the next lines that are stored.
- Existing lines have no `outcome` and stay as they are.
## Acceptance criteria
- [ ] Each line of an agent run has `outcome`. Implementer: `passed` or the failed step as in `Failure.step` (`agent`, `allowed paths`, `inbox`, `gate: tests`, ...). Reviewer: `approved`, `rejected`, `invalid` or `agent`. Both: `limit` when the plan limit stopped the run, `interrupted` for Ctrl+C
- [ ] Each line has `cache_creation_1h_input_tokens`, from `usage.cache_creation.ephemeral_1h_input_tokens`, 0 when it is missing
- [ ] A task that ends blocked adds one line with `task`, `role` `orchestrator`, `outcome` `blocked` and `step`
- [ ] After the plan limit, the lines of all runs of the attempt are in the pending file, the working tree is clean, and the next stored task commits them once
- [ ] After Ctrl+C, the same holds for the finished runs; the interrupted run has a line with `task`, `role`, `attempt`, `model`, `effort` and `outcome` only, and the exception still ends `run.py`
- [ ] The run totals ignore lines without usage numbers
- [ ] The row Metrics of "Operational concerns" describes the new fields and the pending file
- [ ] Tests cover each outcome, the blocked line, the limit and the interruption
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- The report over these lines (C-026)
- Usage of the owner's interactive sessions: it is outside the repository
