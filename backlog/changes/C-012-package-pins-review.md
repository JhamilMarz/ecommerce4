---
id: C-012
title: Review pinned package versions
epic: changes
model: haiku
commit: build(deps)
depends_on: [E03-T011]
---
## Goal
Two pins in `Directory.Packages.props` were set without checking for newer versions. `Microsoft.Extensions.Caching.Hybrid` is at 10.0.0 and may have a newer 10.x release. `Microsoft.Bcl.Cryptography` is pinned only to lift a vulnerable transitive version brought by the Microsoft.IdentityModel packages (NU1903 is an error). Check both and update, keeping the build free of warnings.
## Context (read only these)
- Directory.Packages.props
- src/BuildingBlocks/Platform.Auth/Platform.Auth.csproj
- src/BuildingBlocks/Platform.Testing/Platform.Testing.csproj
## Allowed paths
- Directory.Packages.props
- src/BuildingBlocks/Platform.Auth/Platform.Auth.csproj
- src/BuildingBlocks/Platform.Testing/Platform.Testing.csproj
## Acceptance criteria
- [ ] `Microsoft.Extensions.Caching.Hybrid` uses the latest stable 10.x, or the result says it already does
- [ ] Without the `Microsoft.Bcl.Cryptography` pin the build reports no vulnerability: if so, the pin and both direct references are removed; if not, the pin moves to the latest patched 10.x and a comment names the advisory
- [ ] No other package changes; no commercial-license package
## Verification
dotnet build Platform.slnx && python3 orchestrator/gate.py
## Out of scope
- Other packages
