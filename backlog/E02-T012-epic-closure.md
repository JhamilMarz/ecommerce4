---
id: E02-T012
title: Close E02 and document building blocks
epic: E02
model: haiku
commit: docs(repo)
depends_on: [E02-T001, E02-T002, E02-T003, E02-T004, E02-T005, E02-T006, E02-T007, E02-T008, E02-T009, E02-T010, E02-T011]
---
## Goal
Document the building blocks for the agents of the next epics, so that they use the existing API without reading its code, and make the general docs match what now exists.
## Context (read only these)
- docs/agent-workflow.md (Context levels)
- docs/architecture.md (Repository layout, Cross-cutting)
- docs/roadmap.md (Milestones)
- CLAUDE.md
- README.md
- src/BuildingBlocks/**
- src/Host/Platform.Host/Program.cs
## Allowed paths
- src/BuildingBlocks/Platform.SharedKernel/CLAUDE.md
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- docs/architecture.md
- docs/roadmap.md
- CLAUDE.md
- README.md
## Acceptance criteria
- [ ] Each building block has a `CLAUDE.md` of at most 40 lines: purpose, public API with a short usage example, what does not belong there, test command
- [ ] Every type and method named in those files exists in the code
- [ ] They link to docs instead of repeating rules
- [ ] The E02 row of docs/roadmap.md also names module registration and the Mediator behaviors
- [ ] docs/architecture.md matches the code for `Platform.SharedKernel`, `Platform.Web` and `Platform.Testing`; parts planned for later epics stay
- [ ] `CLAUDE.md` says that the tests need Docker and stays within 80 lines
- [ ] Every command in `README.md` that this epic added was run and works
## Verification
python3 orchestrator/gate.py && wc -l CLAUDE.md src/BuildingBlocks/*/CLAUDE.md
## Out of scope
- Decomposing E03
- Code changes; report any defect found instead of fixing it
