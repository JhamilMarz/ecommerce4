---
id: E01-T012
title: Project skills
epic: E01
model: sonnet
commit: feat(skills)
depends_on: [E01-T004, E01-T009]
---
## Goal
Write the four procedures that agents repeat, so tasks can name a skill instead of explaining the steps.
## Context (read only these)
- docs/agent-workflow.md (Context levels, Task file, Skills)
- docs/architecture.md (Repository layout, Module anatomy)
- docs/conventions.md (Naming, Vertical slice anatomy, Persistence)
- tests/Platform.Architecture.Tests/Platform.Architecture.Tests.csproj
## Allowed paths
- .claude/skills/**
## Acceptance criteria
- [ ] `new-task`, `new-module`, `new-slice` and `add-migration` each have a `SKILL.md` with name, a description that says when to use it, and numbered steps; at most 60 lines each
- [ ] `new-task` ends by running `python3 orchestrator/backlog.py validate`
- [ ] `new-module` covers project, `.Contracts`, module `CLAUDE.md` (at most 40 lines), schema, test project and `Platform.slnx`; it states that architecture tests find the module through the glob
- [ ] `new-slice` says to copy the golden slice named in the module `CLAUDE.md`, and to stop and report if there is none
- [ ] `add-migration` covers both module and tenant schema migrations, and states that applied migrations are never edited
- [ ] Skills link to docs instead of repeating rules; no invented APIs for code that does not exist yet
## Verification
wc -l .claude/skills/*/SKILL.md
## Out of scope
- Code templates; `new-slice` and `add-migration` are refined in E04, when the golden slice and first DbContext exist
