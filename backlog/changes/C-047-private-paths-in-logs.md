---
id: C-047
title: Keep paths and query strings out of hosting logs
epic: changes
model: sonnet
commit: fix(web)
depends_on: [E05-T011]
---
## Goal
ASP.NET Core hosting logs "Request starting/finished ... path?query" at Information (`Microsoft.AspNetCore.Hosting.Diagnostics`), so `GET /api/identity/users?search=<name or email>` puts personal data in logs as soon as that level is on (golden rule 8). Drop or rewrite the two messages in `Platform.Web`, at every configured level.
## Context (read only these)
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Web/Logging/PathFreeLoggerFactory.cs
- src/BuildingBlocks/Platform.Web/Logging/PlatformLoggingExtensions.cs
- tests/Platform.Host.Tests/Identity/ReadUsersEndpointTests.cs
- docs/security/asvs/V14.md
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- docs/security/asvs/V14.md
## Acceptance criteria
- [ ] With every level recorded, no log entry has the path values or the query string of a request
- [ ] Trace continuation still works (incoming `traceparent` keeps its trace id); a test proves it
- [ ] `Should_NotLogPersonalData_When_ReadingUsers` also sends a `search` and passes
- [ ] ASVS V14.2.1 says what is proven and what stays open (the search text is still in the URL, proxy logs)
## Verification
dotnet test tests/Platform.Host.Tests --filter "FullyQualifiedName~ReadUsers"
## Out of scope
- Moving the search out of the URL
- Proxy access logs (E11)
