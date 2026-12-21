---
id: C-003
title: Effort, pinned models and agent limits
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-001]
---
## Goal
Make each agent run cost a known amount of the owner's usage, which is the Claude Pro plan (5-hour and weekly limits). Today every agent runs at the model's default effort, model aliases change version silently, nothing stops an agent that loops, and implementer results are long. Set effort by role, raise it only on retries, pin model versions, cap turns and estimated spend per agent, shorten results, and keep a table of operational concerns so that none is forgotten again.
## Context (read only these)
- docs/agent-workflow.md (Task file, Orchestrator)
- orchestrator/agents.py
- orchestrator/run.py (complete)
- orchestrator/backlog.py
- orchestrator/tests/test_agents.py
- orchestrator/tests/test_run.py
- orchestrator/tests/test_backlog.py
- .claude/agents/implementer.md
## Allowed paths
- orchestrator/agents.py
- orchestrator/run.py
- orchestrator/backlog.py
- orchestrator/tests/**
- docs/agent-workflow.md
- .claude/agents/implementer.md (write to backlog/proposal/, see rule 7)
## Acceptance criteria
- [ ] `agents.py` maps the task aliases to pinned ids in one place: `opus` → `claude-opus-5-5`, `sonnet` → `claude-sonnet-5-5`, `haiku` → `claude-haiku-5-5`; every command passes the id, never the alias
- [ ] Every agent command passes `--effort`. Defaults: implementer `medium` for `sonnet` and `haiku`, `high` for `opus`; reviewer `high`; a task with `triage: true` runs its implementer at `high`
- [ ] Optional task field `effort:` (`low`, `medium`, `high`, `xhigh`) overrides the implementer default; `backlog.py validate` rejects any other value
- [ ] Each implementer retry runs one effort level above the previous attempt, capped at `high` (`xhigh` for `opus`); a review-only retry does not change the reviewer effort. The attempt line printed by `run.py` shows model and effort
- [ ] Every agent command passes `--max-turns` and `--max-budget-usd` from named constants (implementer 80 turns and 4 USD, reviewer 25 turns and 1 USD), with a comment that the budget is the client's estimate at list price, not the subscription quota
- [ ] Implementer rules: the result has at most 10 lines before the `followups` block; anything worth keeping goes into `followups`
- [ ] `docs/agent-workflow.md` documents effort, pinned models and limits, and has a table "Operational concerns" with columns Concern, How it is handled, Status. Rows: model per task, effort, pinned model versions, fresh context per task, retries and stuck detection, timeout, turn and spend caps per agent, usage limit of the plan (C-004), per-run cap (C-004), metrics (C-004), permission denials (C-004), findings inbox and triage, context size checks (C-005), secret scan (C-005), parallel agents (deferred, roadmap), notifications (not handled)
- [ ] Unit tests cover the alias mapping, effort defaults, task override, validation, retry escalation and its cap, and the limit flags in both commands
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- JSON output, metrics, usage-limit pause and per-run cap (C-004)
- Gate checks for context size and secrets (C-005)
