---
id: C-019
title: Tenant and user ids in the slow request warning
epic: changes
model: sonnet
commit: fix(web)
depends_on: [E04-T013]
---
## Goal
The slow request warning is logged outside the identity log scope, so it has no `TenantId` or `UserId`. Add them. Also guard with a test that the `Service` scope is opened first: today its test builds `RequestContextMiddleware` by hand and would pass if the middleware moved.
## Context (read only these)
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Web/PlatformWebExtensions.cs
- src/BuildingBlocks/Platform.Web/Logging/**
- tests/Platform.Web.Tests/LoggingTests.cs
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
## Acceptance criteria
- [ ] A slow request of a tenant user logs a warning with `TenantId` and `UserId`; an anonymous one with neither
- [ ] A test that builds the real pipeline fails when `RequestContextMiddleware` is not the first middleware of `UsePlatformWeb`
## Verification
dotnet test tests/Platform.Web.Tests
## Out of scope
- Exception handling (C-018)
