---
id: C-068
title: Fix a blocker that spans several files
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [E05-T011]
---
## Goal
A blocker whose cause is in several files stops the run. The implementer is told to report one `blocker` with one `path`, so C-049 named three files in the text and C-067 could change only the first; the task then blocked again. `_fix_refusal` also rejects blockers that name more than one file. Let one fix task change every file that the blockers name, up to a limit.
## Context (read only these)
- docs/agent-workflow.md (Inbox and triage, Orchestrator, Blocker fix)
- .claude/agents/implementer.md
- orchestrator/blocker.py
- orchestrator/run.py
- orchestrator/tests/test_blocker.py
## Allowed paths
- .claude/agents/implementer.md
- orchestrator/blocker.py
- orchestrator/run.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Acceptance criteria
- [ ] The implementer rules ask for one `blocker` per file to fix, each with its own `path` and exact fix, and for all of them in the same answer
- [ ] Blockers in 2 to 5 distinct files give one fix task with exactly those files in `Context` and `Allowed paths`; the limit is a named constant
- [ ] Every file passes `blocker.refusal`; if one is refused, no fix task starts and the output names that file
- [ ] More than 5 files, or a file in `tests/Platform.Architecture.Tests/` together with a file outside it, wait for the owner with the reason in the output
- [ ] A blocker in one file and a rules task behave as before; a task still gets one automatic fix per run, and a fix gets none
- [ ] Every reported cause is in the task file, still quoted as data, and the file stays below `checks.TASK_MAX_LINES`
- [ ] `docs/agent-workflow.md` describes it, and there is one test per case
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_*.py"
## Out of scope
- Reading file names out of the text of a blocker
- More than one automatic fix per task and run
- Gaps of resume and set-aside tasks (C-059)
