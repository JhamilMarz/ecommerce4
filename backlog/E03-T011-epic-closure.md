---
id: E03-T011
title: Close E03 and document building blocks
epic: E03
model: haiku
commit: docs(repo)
depends_on: [E03-T001, E03-T002, E03-T003, E03-T004, E03-T005, E03-T006, E03-T007, E03-T008, E03-T009, E03-T010]
---
## Goal
Document `Platform.Auth` and `Platform.MultiTenancy` for the agents of the next epics, so that they use the API without reading its code, and make the general docs match what now exists.
## Context (read only these)
- docs/agent-workflow.md (Context levels)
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
## Acceptance criteria
- [ ] `Platform.Auth` and `Platform.MultiTenancy` each have a `CLAUDE.md` of at most 40 lines: purpose, public API with a short usage example, what does not belong there, test command
- [ ] `Platform.Testing/CLAUDE.md` documents the fake JWT issuer; `Platform.Web/CLAUDE.md` shows the host order with authentication
- [ ] Every type and method named in those files exists in the code
- [ ] They link to docs instead of repeating rules
- [ ] docs/architecture.md matches the code for `Platform.Auth`, `Platform.MultiTenancy` and `Platform.Testing`, including the Logs row of Cross-cutting; parts planned for later epics stay (service-to-service tokens: E09)
- [ ] `CLAUDE.md` stays within 80 lines
- [ ] Every command and setting in `README.md` that this epic added was checked and works
## Verification
python3 orchestrator/gate.py && wc -l CLAUDE.md src/BuildingBlocks/*/CLAUDE.md
## Out of scope
- Decomposing E04
- Code changes; report any defect found instead of fixing it
