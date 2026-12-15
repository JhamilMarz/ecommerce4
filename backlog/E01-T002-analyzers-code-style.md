---
id: E01-T002
title: Analyzers and code style
epic: E01
model: sonnet
commit: build(repo)
depends_on: [E01-T001]
---
## Goal
Turn the conventions that tools can check into build errors, so agents do not depend on memory.
## Context (read only these)
- docs/conventions.md (General, Time money language, Logging)
- Directory.Build.props, Directory.Packages.props
## Allowed paths
- .editorconfig, BannedSymbols.txt, Directory.Build.props, Directory.Packages.props
- src/** (only fixes required by the new rules)
## Acceptance criteria
- [ ] `AnalysisLevel` is `latest-recommended` and `EnforceCodeStyleInBuild` is on
- [ ] `.editorconfig`: UTF-8, LF, final newline, 4 spaces (2 for json/yml/xml/csproj/props), file-scoped namespaces, `_camelCase` private fields, unused usings reported
- [ ] `Microsoft.CodeAnalysis.BannedApiAnalyzers` (reason: enforces the `TimeProvider` rule) is applied to all projects with `PrivateAssets=all`
- [ ] `BannedSymbols.txt` bans `DateTime.Now`, `DateTime.UtcNow`, `DateTime.Today`, `DateTimeOffset.Now`, `DateTimeOffset.UtcNow`; each message says to use `TimeProvider`
- [ ] A temporary `DateTime.UtcNow` in `src/` breaks the build (try it, then remove it; report the error line in the result)
- [ ] Any disabled rule has a one-line reason in `.editorconfig`
## Verification
dotnet build Platform.slnx && dotnet format Platform.slnx --verify-no-changes
## Out of scope
- Module boundary rules (E01-T004)
