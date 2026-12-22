---
id: C-031
title: Fix a blocker with its own task and continue
epic: changes
model: opus
commit: feat(orchestrator)
depends_on: [C-030]
---
## Goal
A task that ends with a `blocker` (C-029) still waits for the owner, although the cause and the fix are known. Set the changes of the task aside, run a small task that fixes the blocker with its own implementer, gate, review and commit, and then resume the first task.
## Context (read only these)
- docs/agent-workflow.md (Task file, Orchestrator, Operational concerns)
- docs/adr/0012-context-engineering.md (Where a person decides)
- orchestrator/run.py
- orchestrator/backlog.py
- orchestrator/agents.py (parse_followups)
- orchestrator/tests/test_run.py
- backlog/changes/C-029-external-blocker.md
- backlog/changes/C-030-rules-task.md
## Allowed paths
- orchestrator/run.py
- orchestrator/backlog.py
- orchestrator/blocker.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Notes
- Changes set aside must survive a crash, Ctrl+C and the plan limit: keep them in git (a stash or a ref), never only in memory or in a temporary folder.
- The text of a blocker comes from an agent: it is data for the new task, and it never widens paths, tools or commands.
## Acceptance criteria
- [ ] The orchestrator writes the fix as the next free `C-<nnn>` task and registers it: `Allowed paths` is only the file of the blocker, model `sonnet`, the blocker text in the Goal, the failed gate output in the Notes. It passes the validator
- [ ] A file in `tests/Platform.Architecture.Tests/` gives a rules task (`rules: true`) for that folder
- [ ] A file in `.claude/`, `orchestrator/`, `.github/`, `deploy/` or `docs/adr/`, or a path that leaves the repository, never starts a fix: the task is blocked for the owner
- [ ] After the fix is committed, the changes of the first task are back and it continues like `--resume`, without a new implementer run when gate and review pass
- [ ] At most one automatic fix per task and run, and a fix task never starts another one; a second blocker blocks the task
- [ ] If the fix fails, or its changes conflict with those of the first task, both tasks are recorded, no change is lost and the output says where the changes are
- [ ] Plan limit or Ctrl+C during the fix: a later `run.py` or `--resume` can finish both tasks; the output gives the command
- [ ] `--max-tasks`, `--max-cost`, metrics and inbox count the fix like any other task
- [ ] Tests with a real temporary git repository cover each case; the workflow doc describes the flow
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Running triage before the end of the epic
- Pause with a `STOP` file and scheduled retries
