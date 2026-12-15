---
id: E01-T003
title: Test baseline
epic: E01
model: sonnet
commit: test(host)
depends_on: [E01-T002]
---
## Goal
Set up the shared test configuration and one real test, so `dotnet test`, filters and coverage collection work before any feature exists.
## Context (read only these)
- docs/conventions.md (Testing)
- Directory.Build.props, Directory.Packages.props
- src/Host/Platform.Host/Program.cs
## Allowed paths
- tests/Directory.Build.props
- tests/Platform.Host.Tests/**
- Platform.slnx, Directory.Packages.props, .editorconfig
- src/Host/Platform.Host/**
## Notes
- Use `xunit.v3.mtp-off`, **not** `xunit.v3`. With the .NET 10 SDK, `xunit.v3` 4.x makes `dotnet test` fail ("Testing with VSTest target is no longer supported"). The `mtp-off` package keeps the commands in `CLAUDE.md` (`--filter`, positional solution) working.
- Versions checked to work together: `xunit.v3.mtp-off` 4.0.4, `xunit.runner.visualstudio` 4.0.2, `Microsoft.NET.Test.Sdk` 18.13.0, `coverlet.collector` 10.1.1.
- `Microsoft.AspNetCore.Mvc.Testing` must stay on 10.0.x.
## Acceptance criteria
- [ ] `tests/Directory.Build.props` imports the root props and adds the shared test packages; a test project file only lists what is specific to it
- [ ] `Platform.Host.Tests` starts the host with `WebApplicationFactory` and asserts that an unknown route returns 404
- [ ] Running with `--collect:"XPlat Code Coverage"` produces a `coverage.cobertura.xml`
- [ ] `--filter "Category!=E2E"` and `--filter "FullyQualifiedName~<Name>"` both work
## Verification
dotnet test Platform.slnx --filter "Category!=E2E" --collect:"XPlat Code Coverage" --results-directory TestResults
## Out of scope
- `Platform.Testing` (fake JWT, Testcontainers) (E03)
- Coverage thresholds (E01-T006)
