---
id: E05-T011
title: Close E05, triage findings and update docs
epic: E05
model: sonnet
commit: docs(repo)
triage: true
depends_on: [E05-T001, E05-T002, E05-T003, E05-T004, E05-T005, E05-T006, E05-T007, E05-T008, E05-T009, E05-T010]
---
## Goal
Make the docs match what E05 and the change tasks before it built, update the ASVS table, and triage `backlog/inbox.jsonl`, which still has findings since E04: each one becomes a change task or is discarded with a reason.
## Context (read only these)
- docs/agent-workflow.md (Context levels, Inbox and triage)
- backlog/inbox.jsonl
- .claude/skills/new-task/SKILL.md
- docs/architecture.md
- docs/roadmap.md
- docs/conventions.md
- docs/security/asvs/** (rows that E05 changes)
- CLAUDE.md
- README.md
- src/Modules/Identity/Platform.Modules.Identity/CLAUDE.md
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.Keycloak/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
## Allowed paths
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.Keycloak/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- src/Modules/Identity/Platform.Modules.Identity/CLAUDE.md
- docs/architecture.md
- docs/roadmap.md
- docs/conventions.md
- docs/security/asvs/**
- CLAUDE.md
- README.md
- backlog/inbox.jsonl
- backlog/changes/**
- backlog/index.json
## Notes
- Check first if a finding is already fixed: many are about the orchestrator and C-035 or a later task solved them.
## Acceptance criteria
- [ ] Every type, route, permission and error code named in the listed `CLAUDE.md` files exists in the code; each file has at most 40 lines, the root one at most 80
- [ ] docs/architecture.md: Identity is built and has no schema; parts of later epics stay marked as planned
- [ ] docs/security/asvs: the rows of user management, invitations and account locking have their real state and proof
- [ ] docs/roadmap.md: work that E05 left for later epics is in the row of that epic
- [ ] `backlog/inbox.jsonl` is empty. Each entry was fixed here in an allowed doc, became a change task written with the `new-task` skill, or was discarded with the reason in the result
- [ ] Entries about the same file and kind of work share one change task
## Verification
python3 orchestrator/gate.py
## Out of scope
- Decomposing E06
- Code changes: a defect becomes a change task
- Changes to `.claude/`: they become a change task
