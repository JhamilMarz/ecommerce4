---
id: E01-T004
title: Architecture tests
epic: E01
model: opus
commit: test(architecture)
depends_on: [E01-T003]
---
## Goal
Guard module boundaries mechanically. No modules exist yet, so each rule must be proven against small fixture types that violate it; otherwise a rule that matches nothing would look green.
## Context (read only these)
- docs/adr/0001-modular-monolith.md
- docs/architecture.md (Repository layout, Module anatomy)
- docs/conventions.md (Naming, Testing)
- tests/Directory.Build.props
## Allowed paths
- tests/Platform.Architecture.Tests/**
- Platform.slnx, Directory.Packages.props
## Notes
- `TngTech.ArchUnitNET.xUnitV3` 0.13.5 is checked to work with the E01-T003 packages.
- Reference projects with the glob `../../src/**/*.csproj` so new modules are covered without registration.
- ArchUnitNET fails a rule that matches no types; real-code rules must tolerate that until modules exist.
## Acceptance criteria
- [ ] Rule: a module `Platform.Modules.X` depends on another module only through `Platform.Modules.Y.Contracts`
- [ ] Rule: building blocks do not depend on `Platform.Modules.*` or `Platform.Host`
- [ ] Rule: a `.Contracts` project does not depend on any module implementation
- [ ] Rule: in a module implementation only the `<X>Module` entry point is public; EF Core migrations are exempt because the tool generates them public
- [ ] Each rule runs against the real assemblies (green) and has a test showing that it detects a violating fixture
- [ ] Failure messages name the offending type and the rule
## Verification
dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Rules for `samples/` (E09)
- Slice naming rules; decide after the golden slice (E04)
