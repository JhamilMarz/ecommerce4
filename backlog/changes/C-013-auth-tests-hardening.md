---
id: C-013
title: Platform.Auth tests: close review gaps
epic: changes
model: sonnet
commit: test(auth)
depends_on: [E03-T011]
---
## Goal
Reviewers of E03 found small gaps in the Platform.Auth tests. Close them without changing production code.
## Context (read only these)
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- tests/Platform.Auth.Tests/AuthenticationTests.cs
- tests/Platform.Auth.Tests/CurrentUserTests.cs
- tests/Platform.Auth.Tests/PermissionCheckerTests.cs
## Allowed paths
- tests/Platform.Auth.Tests/**
## Acceptance criteria
- [ ] The `/health/*` anonymous tests assert the real status (200, or 503 when a required database is missing), not only "not 401 or 403"
- [ ] A test pins that a platform admin without tenant produces no no-tenant warning, as the Auth `CLAUDE.md` says
- [ ] The no-tenant warning test also covers an invalid tenant key and an invalid tenant id
- [ ] A test shows `AddPlatformAuth` registers `IPermissionChecker` and `HybridCache`
- [ ] The `ServiceProvider` built by `CapturingCache` is disposed
- [ ] The concurrency test of the permission cache does not depend on a fixed 200 ms delay: the fake source is released by the test
## Verification
dotnet test tests/Platform.Auth.Tests
## Out of scope
- Production code; changing what the tests of E03 assert today
