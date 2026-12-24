---
id: C-071
title: Group the findings of a triage into one change task per module
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-070]
---
## Goal
A triage turns each inbox entry into its own change task, so small findings each pay a whole cycle (agent, gate, reviewers): 44 change tasks against 24 epic tasks in E04 and E05, most under 300 lines. Group the kept findings of a triage by module into one change task each, inside the size range of the Task file rule, and check it deterministically.
## Context (read only these)
- docs/agent-workflow.md (Inbox and triage, Task file)
- .claude/skills/new-task/SKILL.md (Triage task of an epic)
- orchestrator/run.py (triage step, `_inbox_entries`)
- orchestrator/backlog.py (front matter fields, `validate`)
- orchestrator/tests/test_backlog.py
## Allowed paths
- orchestrator/run.py
- orchestrator/backlog.py
- orchestrator/tests/**
- docs/agent-workflow.md
- .claude/skills/new-task/SKILL.md (write to backlog/proposal/, see rule 7)
## Acceptance criteria
- [ ] Module of a finding, from its `path`: `src/Modules/<M>/`, `src/BuildingBlocks/<B>/`, `src/Host/`, `tests/<Project>/` mapped to the project it tests, `orchestrator/`, `docs/`, `deploy/`; `""` or other paths: `other`
- [ ] Optional front matter field `findings_of: <triage task id>` on a change task created by a triage; the validator accepts it only on `epic: changes`
- [ ] After the implementer of a triage task, the attempt fails (step `inbox`, retried like a gate failure) when two new change tasks with the same `findings_of` have the same module, except when one of them states `split: size` in its Goal; the failure names both tasks
- [ ] The skill and the doc say: one change task per module; split only to stay within the size range; a blocker or security defect may stay alone and says why
- [ ] Unit tests: module mapping, two tasks of one module fail, split by size passes, tasks of different modules pass
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Grouping change tasks written by the owner in an interactive session
