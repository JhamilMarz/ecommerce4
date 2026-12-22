---
id: C-029
title: Stop retrying a failure with a cause outside the task
epic: changes
model: sonnet
effort: high
commit: feat(orchestrator)
depends_on: [C-028]
---
## Goal
The four gate retries of E04 had a cause outside the task: flaky tests and a bug in the architecture tests. They cost 1.64 USD and the implementer had to diagnose again each time. Let the implementer report a `blocker` that ends the retries, give a normal retry the previous answer, and keep the findings of a blocked task.
## Context (read only these)
- docs/agent-workflow.md (Inbox and triage, Orchestrator, Operational concerns)
- orchestrator/agents.py
- orchestrator/run.py
- orchestrator/backlog.py (is_allowed)
- orchestrator/tests/test_run.py
- orchestrator/tests/test_agents.py
## Allowed paths
- orchestrator/agents.py
- orchestrator/run.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Notes
- Agents report the type only after C-032 changes their rules. Until then this code must not change the result of any task.
- A blocker never makes a failed gate pass: it only decides whether another implementer run makes sense.
## Acceptance criteria
- [ ] `blocker` is a valid followup type; `path` names the file to fix and `text` the cause and the exact fix
- [ ] Gate failed and the last answer has a `blocker` whose `path` is outside `Allowed paths`: no retry; the task is blocked with the step, the gate output and the blocker in the failure file
- [ ] A `blocker` with an empty `path` or one inside `Allowed paths`, or a failure at `allowed paths`, `inbox` or `review`: retried as today
- [ ] Gate passed: the blocker goes to the inbox like any other finding
- [ ] The prompt of a retry has, after the failure, the previous answer without its `followups` block, at most its last 40 lines, marked as the report of the previous attempt
- [ ] The failure file keeps the findings of all attempts and roles in a form `--resume` reads; after a successful resume each one is in the inbox once
- [ ] The three rows of "Operational concerns" on these problems are `Done`, and the table of types has `blocker`
- [ ] Tests cover every case above
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Fixing the blocker without the owner (C-031)
- Rules of the implementer (C-032)
