---
id: C-032
title: Prompt rules for blockers, Haiku and narrow context
epic: changes
model: sonnet
effort: high
commit: feat(orchestrator)
depends_on: [C-031]
---
## Goal
Make the agents use what C-028 to C-031 added, in one change of `.claude/` so that the owner approves only once. Also stop tasks from listing whole modules as `Context`: `src/Modules/Tenants/**` made each slice of E04 read 15k to 20k tokens, and it grows with the module.
## Context (read only these)
- docs/agent-workflow.md
- .claude/agents/implementer.md
- .claude/agents/reviewer.md
- .claude/skills/new-task/SKILL.md
- orchestrator/backlog.py
- orchestrator/tests/test_backlog.py
## Allowed paths
- .claude/agents/implementer.md
- .claude/agents/reviewer.md
- .claude/skills/new-task/SKILL.md
- orchestrator/backlog.py
- orchestrator/tests/test_backlog.py
- docs/agent-workflow.md
## Notes
- Rule 6 of the implementer ("fix what fails") and rule 10 ("give the exact manual fix") are the ones to change. Rewrite rules instead of adding text: no prompt file may grow by more than 5 lines.
## Acceptance criteria
- [ ] Implementer: when the cause of a failure is outside `Allowed paths`, it stops, does not work around it in its own files, and reports one `blocker` with the file and the exact fix. It first proves the cause, for example with the failing test and its stack trace
- [ ] Implementer and reviewer: a rules task may add or correct a rule, never relax one; for all other tasks the ban on the architecture tests stays
- [ ] Skill `new-task`: when to use `haiku`, as in `docs/agent-workflow.md`; a finding in the architecture tests becomes a rules task instead of being discarded
- [ ] Skill `new-task`: `Context` names the golden slice and exact files; `**` only for small folders
- [ ] The validator rejects a `todo` task when one `**` pattern of its `Context` matches files with more than 30,000 characters in total, and names pattern and size. `bin/`, `obj/` and triage tasks are excluded; a pattern that matches nothing is accepted
- [ ] `docs/agent-workflow.md` has the limit, and its rows on these problems are `Done`
- [ ] Tests cover a pattern below and above the limit, a build folder, a `done` task and a triage task
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Rewriting the task files that are `done`
- Skills `new-module`, `new-slice` and `add-migration`
