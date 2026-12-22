---
id: C-023
title: Close test gaps of Persistence, Keycloak and Auth
epic: changes
model: sonnet
commit: test(repo)
depends_on: [E04-T013]
---
## Goal
Three tests prove less than their names say, or a documented path has none. Fix only the tests.
## Context (read only these)
- tests/Platform.Persistence.Tests/**
- tests/Platform.Keycloak.Tests/KeycloakClientTests.cs
- tests/Platform.Keycloak.Tests/KeycloakTestApp.cs
- tests/Platform.Auth.Tests/PermissionCheckerTests.cs
- src/BuildingBlocks/Platform.Persistence/CLAUDE.md
## Allowed paths
- tests/Platform.Persistence.Tests/**
- tests/Platform.Keycloak.Tests/**
- tests/Platform.Auth.Tests/**
## Acceptance criteria
- [ ] Persistence: opening with a wrong password logs `Error` and records one error log entry, not a `Warning`
- [ ] Keycloak: the 401 retry test sends a non-seekable body to a stub that does not buffer it, so it fails without `LoadIntoBufferAsync` in `KeycloakTokenHandler`
- [ ] Auth: the concurrent first-check test opens the source only after all 10 checks are in flight
## Verification
dotnet test Platform.slnx
## Out of scope
- Code changes under `src/`
