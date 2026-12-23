---
id: C-036
title: Turn on every .NET security analyzer rule
epic: changes
model: haiku
commit: build(repo)
depends_on: []
---
## Goal
ADR-0014 asks for all security analyzer rules of .NET as errors. Today `AnalysisLevel` is `latest-recommended`, which enables only a part of them.
## Context (read only these)
- docs/adr/0014-verifiable-security.md
- Directory.Build.props
## Allowed paths
- Directory.Build.props
## Notes
- Set `AnalysisModeSecurity` to `All` next to `AnalysisLevel`, with a comment that names ADR-0014. `TreatWarningsAsErrors` already makes them errors.
- Tried on 2026-12-23 with `-p:AnalysisModeSecurity=All`: the solution builds with 0 warnings, so no code change is expected.
## Acceptance criteria
- [ ] `Directory.Build.props` sets the property for every project, tests included
- [ ] No rule is disabled and no `NoWarn`, `#pragma` or `SuppressMessage` is added
- [ ] The solution builds without warnings
## Verification
dotnet build Platform.slnx --no-incremental -warnaserror
## Out of scope
- The requirement table (C-039 and later)
- Analyzer packages that are not part of the SDK
