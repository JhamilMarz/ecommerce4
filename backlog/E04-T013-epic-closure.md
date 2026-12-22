---
id: E04-T013
title: Close E04, triage findings and update docs
epic: E04
model: sonnet
commit: docs(repo)
triage: true
depends_on: [E04-T001, E04-T002, E04-T003, E04-T004, E04-T005, E04-T006, E04-T007, E04-T008, E04-T009, E04-T010, E04-T011, E04-T012]
---
## Goal
Make the docs match what E04 built, so that the agents of the next epics copy the golden slice and use the new building blocks without reading their code. Also triage `backlog/inbox.jsonl`, which still has findings of E03 and its change tasks: each one becomes a change task or is discarded with a reason.
## Context (read only these)
- docs/agent-workflow.md (Context levels, Inbox and triage)
- backlog/inbox.jsonl
- .claude/skills/new-task/SKILL.md
- docs/architecture.md
- docs/roadmap.md (Milestones)
- docs/conventions.md
- CLAUDE.md
- README.md
- src/BuildingBlocks/**
- src/Modules/Tenants/**
- src/Host/Platform.Host/Program.cs
## Allowed paths
- src/BuildingBlocks/Platform.SharedKernel/CLAUDE.md
- src/BuildingBlocks/Platform.Persistence/CLAUDE.md
- src/BuildingBlocks/Platform.Keycloak/CLAUDE.md
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.MultiTenancy/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/Modules/Tenants/Platform.Modules.Tenants/CLAUDE.md
- docs/architecture.md
- docs/roadmap.md
- docs/conventions.md
- CLAUDE.md
- README.md
- backlog/inbox.jsonl
- backlog/changes/**
- backlog/index.json
## Acceptance criteria
- [ ] Every type, method, route and error code named in the `CLAUDE.md` files of the module and the building blocks exists in the code; each file has at most 40 lines
- [ ] docs/architecture.md matches the code for `Platform.Persistence`, `Platform.Keycloak`, `Platform.Testing` and the Tenants module; parts of later epics stay marked as planned
- [ ] docs/roadmap.md: work that E04 left for later epics is in the row of that epic
- [ ] `CLAUDE.md` stays within 80 lines
- [ ] `backlog/inbox.jsonl` is empty. Each entry was fixed here in an allowed doc, became a change task written with the `new-task` skill and registered after this task, or was discarded with the reason in the result
- [ ] Entries about the same file and kind of work share one change task; each task fits the size of docs/agent-workflow.md
## Verification
python3 orchestrator/gate.py
## Out of scope
- Decomposing E05
- Code changes: a defect becomes a change task
- Changes to `.claude/`: they become a change task
