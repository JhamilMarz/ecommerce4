---
id: E01-T011
title: Orchestrator reviewer and commit
epic: E01
model: sonnet
commit: feat(orchestrator)
depends_on: [E01-T010]
---
## Goal
Complete the loop: an independent reviewer checks the diff, then the orchestrator commits and continues with the next task.
## Context (read only these)
- docs/agent-workflow.md (Orchestrator)
- docs/conventions.md (Git, Definition of Done)
- orchestrator/run.py
- orchestrator/agents.py
- orchestrator/backlog.py
## Allowed paths
- orchestrator/**
- .claude/agents/reviewer.md
## Acceptance criteria
- [ ] The reviewer is a new process with read-only tools; it receives the task file and the full diff, including new files
- [ ] It checks acceptance criteria, allowed paths and the ADRs listed in the task, and answers JSON `{"approved": bool, "reasons": [..]}`; an unreadable answer is not an approval
- [ ] A rejection sends the reasons to the implementer and uses the same retry budget as the gate
- [ ] On approval: status `done` and the task changes go into one commit `<commit>: <title, first letter lower case> [<id>]`; never pushes
- [ ] The loop continues until no task is ready, then prints a summary of done, blocked and waiting tasks
- [ ] Unit tests in a temporary git repository: approve, reject then approve, rejections exhausted, invalid JSON, commit content and message
## Verification
python3 -m unittest discover -s orchestrator/tests
## Out of scope
- Parallel agents (deferred, see docs/roadmap.md)
