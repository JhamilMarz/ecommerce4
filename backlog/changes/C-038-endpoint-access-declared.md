---
id: C-038
title: Check that every endpoint declares its access
epic: changes
model: sonnet
commit: feat(auth)
depends_on: [C-037]
---
## Goal
The fallback policy only asks for a signed-in user, so an endpoint that forgets `.RequirePermission(...)` is open to every user of every tenant. ADR-0014 asks for a check that finds it.
## Context (read only these)
- docs/adr/0014-verifiable-security.md
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.Auth/RequirePermissionExtensions.cs
- tests/Platform.Host.Tests/HostFactory.cs
- tests/Platform.Host.Tests/AuthTests.cs
## Allowed paths
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Auth.Tests/**
- tests/Platform.Host.Tests/**
## Notes
- Read the endpoints of the real host from its `EndpointDataSource`; do not search the source text.
- The requirement types are internal. Prefer one small public metadata type, added by both extension methods, over making them public.
## Acceptance criteria
- [ ] A host test fails for each route without `.RequirePermission(...)` or `.RequirePlatformAdmin()`, and the message names method and route
- [ ] Anonymous routes, and routes for any signed-in user, pass only when they are in an explicit list in the test, with a reason; today only the health routes are
- [ ] A test proves that the check finds an endpoint with only the fallback policy, and one with a bare `.RequireAuthorization()`
- [ ] The behavior of the two extension methods does not change
## Verification
dotnet test tests/Platform.Auth.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Manifest and catalog of permissions (E06)
- Rules in tests/Platform.Architecture.Tests
