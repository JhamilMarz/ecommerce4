---
id: C-046
title: Log rejected tokens and denied permissions
epic: changes
model: sonnet
commit: feat(auth)
depends_on: [C-045]
---
## Goal
401 and 403 leave no trace: the framework logs them at Information under `Microsoft.AspNetCore`, filtered to Warning (ASVS V16.3.1, V16.3.2). Write one security log entry for each.
## Context (read only these)
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.Auth/PlatformAuthExtensions.cs
- src/BuildingBlocks/Platform.Auth/ProblemAuthorizationResultHandler.cs
- src/BuildingBlocks/Platform.Auth/JwtBearerOptionsSetup.cs
- tests/Platform.Auth.Tests/AuthLoggingTests.cs
- docs/security/asvs/V16.md
## Allowed paths
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Auth.Tests/**
- docs/security/asvs/V16.md
## Acceptance criteria
- [ ] A rejected token → one entry with the failure type, visible under the default log filters
- [ ] A 403 → one entry with the user id and tenant id, visible under the default log filters
- [ ] No entry has a token, a claim value other than those ids, a path with data or a query string; a test proves it
- [ ] A request without a token writes no more than one entry
- [ ] ASVS rows V16.3.1 and V16.3.2 have their real state and proof
## Verification
dotnet test tests/Platform.Auth.Tests
## Out of scope
- Keycloak events, shipping logs, client IP behind a proxy (E11)
