---
id: C-010
title: Public 500 Problem Details helper shared by building blocks
epic: changes
model: sonnet
commit: refactor(web)
depends_on: [E03-T011]
---
## Goal
`TenantSchemaMiddleware` builds the 500 Problem Details body by hand, with a hardcoded type URI, because `PlatformProblems` and `ProblemDetailsEnricher` are internal to Platform.Web. The format can drift from docs/errors.md. Expose one public helper in Platform.Web that writes the 500 `GENERAL.UNEXPECTED` response with `type`, `instance` and `traceId`, and use it in the middleware.
## Context (read only these)
- src/BuildingBlocks/Platform.Web/Problems/PlatformProblems.cs
- src/BuildingBlocks/Platform.Web/Problems/ProblemDetailsEnricher.cs
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.MultiTenancy/TenantSchemaMiddleware.cs
- docs/errors.md (Problem Details)
## Allowed paths
- src/BuildingBlocks/Platform.Web/Problems/**
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.MultiTenancy/TenantSchemaMiddleware.cs
- tests/Platform.Web.Tests/**
- tests/Platform.MultiTenancy.Tests/TenantSchemaProvisioningTests.cs
## Acceptance criteria
- [ ] A public helper in `Platform.Web.Problems` writes the 500 response; its output equals what the global exception handler writes (same type URI, code, `instance`, `traceId`); a test compares them
- [ ] `TenantSchemaMiddleware` uses it; no Problem Details literal remains in Platform.MultiTenancy
- [ ] The provisioning failure test still passes without changes to its assertions
- [ ] The Platform.Web `CLAUDE.md` names the helper and stays within 40 lines
## Verification
dotnet test tests/Platform.Web.Tests && dotnet test tests/Platform.MultiTenancy.Tests
## Out of scope
- Other status codes; other building blocks
