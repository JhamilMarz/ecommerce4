---
id: C-048
title: Send Cache-Control no-store on API responses
epic: changes
model: sonnet
commit: feat(web)
depends_on: [C-047]
---
## Goal
Responses with personal data carry no cache header, so a proxy or a later cache could store them (ASVS V14.2.2). Set `Cache-Control: no-store` once in the shared pipeline of `Platform.Web`.
## Context (read only these)
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Web/PlatformWebExtensions.cs
- tests/Platform.Web.Tests/PlatformWebExtensionsTests.cs
- docs/security/asvs/V14.md
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- docs/security/asvs/V14.md
## Acceptance criteria
- [ ] Success, Problem Details (401, 403, 404, 422, 500) and health responses have `Cache-Control: no-store`; tests prove it
- [ ] ASVS V14.2.2 has its real state and proof
## Verification
dotnet test tests/Platform.Web.Tests
## Out of scope
- Other security headers (ASVS V3, E11)
