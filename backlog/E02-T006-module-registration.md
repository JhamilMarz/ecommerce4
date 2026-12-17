---
id: E02-T006
title: Module registration
epic: E02
model: sonnet
commit: feat(web)
depends_on: [E02-T003]
---
## Goal
Define the contract that a module entry point implements to register its services and endpoints. A host then composes modules from one list, and E04 can add the first module without designing this.
## Context (read only these)
- docs/architecture.md (Module anatomy)
- docs/adr/0001-modular-monolith.md
- docs/conventions.md (Naming, Testing)
- src/BuildingBlocks/Platform.Web/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- .claude/skills/new-module/SKILL.md
## Notes
- Modules are listed explicitly in the host. No assembly scanning: an explicit list is faster at startup and easy to follow.
## Acceptance criteria
- [ ] `IModule` in `Platform.Web` has a name, a method that registers services with access to configuration, and a method that maps endpoints
- [ ] A host registers a list of modules in one call and maps their endpoints in another
- [ ] Two modules with the same name fail at startup with a message that names the module
- [ ] A test with two fixture modules proves that services are registered and endpoints respond
- [ ] `Platform.Host` uses both calls with an empty module list
- [ ] The `new-module` skill says that `<M>Module` implements `IModule` and where the host lists it; the skill stays within 60 lines
## Verification
dotnet test tests/Platform.Web.Tests
## Out of scope
- Manifest with permissions and menu items (E06)
- The first real module (E04)
