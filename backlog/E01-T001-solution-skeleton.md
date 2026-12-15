---
id: E01-T001
title: Solution skeleton
epic: E01
model: sonnet
commit: build(repo)
depends_on: []
---
## Goal
Create the .NET solution with central build configuration and the two smallest projects (`Platform.SharedKernel`, `Platform.Host`), so every later task only adds code.
## Context (read only these)
- docs/conventions.md (General)
- docs/architecture.md (Repository layout)
## Allowed paths
- Platform.slnx, global.json, Directory.Build.props, Directory.Packages.props, .gitignore
- src/BuildingBlocks/Platform.SharedKernel/**
- src/Host/Platform.Host/**
## Acceptance criteria
- [ ] `global.json` pins SDK `10.0.100` with `rollForward: latestFeature`
- [ ] `Directory.Build.props`: `net10.0`, `LangVersion` latest, `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`, deterministic build; project files do not repeat these
- [ ] `Directory.Packages.props`: central package management enabled; no packages added by this task
- [ ] `Platform.SharedKernel` is an empty class library; `Platform.Host` is a minimal web app that starts and references it
- [ ] `.gitignore` covers bin/obj, IDE files, `TestResults/`, `__pycache__/`, `.env` and `.env.*` but not `*.env.example`
- [ ] `dotnet build Platform.slnx` has zero warnings
## Verification
dotnet build Platform.slnx
## Out of scope
- Analyzers and code style (E01-T002), tests (E01-T003)
- Health endpoints, logging, Problem Details (E02)
- Empty projects for the other building blocks; their own tasks create them
