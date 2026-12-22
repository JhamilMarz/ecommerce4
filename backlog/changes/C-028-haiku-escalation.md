---
id: C-028
title: Retry a failed Haiku task with Sonnet
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-027]
---
## Goal
Haiku costs about 1/20 of Sonnet per token and finished its two tasks of E04 at the first attempt, so it will get more of the mechanical change tasks. A failure must not depend on the same small model: every later implementer run of a Haiku task uses Sonnet.
## Context (read only these)
- orchestrator/agents.py (implementer_effort, run_implementer, constants)
- orchestrator/run.py (complete, _observe, resume)
- orchestrator/tests/test_run.py
- orchestrator/tests/test_agents.py
- docs/agent-workflow.md (Task file; Models, effort and limits)
## Allowed paths
- orchestrator/agents.py
- orchestrator/run.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Acceptance criteria
- [ ] The first implementer run of a `haiku` task uses Haiku. Each later one uses Sonnet, starting at the default effort of Sonnet and then one level more per retry, up to its cap. An `effort:` of the task higher than that is kept
- [ ] The first implementer run after `--resume` of a `haiku` task already uses Sonnet, because Haiku failed before
- [ ] Tasks with `sonnet` and `opus` behave as today
- [ ] The printed attempt line and the metrics line show the model that really ran
- [ ] `docs/agent-workflow.md` describes the change of model, and when a task may use `haiku`: the task already describes the solution and touches few files; never for authentication, permissions, tenant isolation, concurrency, migrations or the orchestrator
- [ ] Tests cover a retry after the gate, a retry after a rejection, and the resume
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Escalation from Sonnet to Opus
- The same rule in the skill `new-task` (C-032)
- The reviewer, which stays on Sonnet
