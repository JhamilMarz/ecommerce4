---
id: E03-T011
title: Close E03, triage findings and document building blocks
epic: E03
model: sonnet
commit: docs(repo)
triage: true
depends_on: [E03-T001, E03-T002, E03-T003, E03-T004, E03-T005, E03-T006, E03-T007, E03-T008, E03-T009, E03-T010]
---
## Goal
Document `Platform.Auth` and `Platform.MultiTenancy` for the agents of the next epics, so that they use the API without reading its code, and make the general docs match what now exists. Also triage `backlog/inbox.jsonl`: every finding the agents stored becomes a change task or is discarded with a reason, so no gap passes to the next epic.
## Context (read only these)
- docs/agent-workflow.md (Context levels, inbox and triage)
- backlog/inbox.jsonl
- .claude/skills/new-task/SKILL.md
- docs/architecture.md (Repository layout, Request flow and authorization, Data, Cross-cutting)
- docs/roadmap.md (Milestones)
- CLAUDE.md
- README.md
- src/BuildingBlocks/**
- src/Host/Platform.Host/Program.cs
## Allowed paths
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.MultiTenancy/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- docs/architecture.md
- docs/roadmap.md
- CLAUDE.md
- README.md
- docs/conventions.md
- backlog/inbox.jsonl
- backlog/changes/**
- backlog/index.json
## Acceptance criteria
- [ ] `Platform.Auth` and `Platform.MultiTenancy` each have a `CLAUDE.md` of at most 40 lines: purpose, public API with a short usage example, what does not belong there, test command
- [ ] `Platform.Testing/CLAUDE.md` documents the fake JWT issuer; `Platform.Web/CLAUDE.md` shows the host order with authentication
- [ ] Every type and method named in those files exists in the code
- [ ] They link to docs instead of repeating rules
- [ ] docs/architecture.md matches the code for `Platform.Auth`, `Platform.MultiTenancy` and `Platform.Testing`, including the Logs row of Cross-cutting; parts planned for later epics stay (service-to-service tokens: E09)
- [ ] `CLAUDE.md` stays within 80 lines
- [ ] `backlog/inbox.jsonl` is empty. Each entry was either: a convention or doc mismatch fixed here in an allowed doc; a change task in `backlog/changes/` written with the `new-task` skill and registered in `backlog/index.json` after this task; or discarded, with the reason in the result
- [ ] Each new change task has at most one finding type and fits the task size of docs/agent-workflow.md
- [ ] Every command and setting in `README.md` that this epic added was checked and works
## Verification
python3 orchestrator/gate.py && wc -l CLAUDE.md src/BuildingBlocks/*/CLAUDE.md
## Out of scope
- Decomposing E04
- Code changes: a defect becomes a change task
- Changes to `.claude/`: they become a change task
