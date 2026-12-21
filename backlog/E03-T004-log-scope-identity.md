---
id: E03-T004
title: Tenant and user ids in logs and error log
epic: E03
model: sonnet
commit: feat(auth)
depends_on: [E03-T003]
---
## Goal
Add `TenantId` and `UserId` to the log scope of authenticated requests (ADR-0007) and fill `tenant_id` and `user_id` of the error log for unhandled exceptions, so that support can filter logs and errors by tenant and user.
## Context (read only these)
- docs/adr/0007-logging-tracing.md
- docs/errors.md (Error log)
- docs/conventions.md (Logging, Testing)
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Web/Logging/**
- src/BuildingBlocks/Platform.Web/ErrorLog/**
- src/BuildingBlocks/Platform.Web/Problems/**
- src/BuildingBlocks/Platform.Web/PlatformWebExtensions.cs
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Web.Tests/**
- tests/Platform.Auth.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Web.Tests/**
- tests/Platform.Auth.Tests/**
## Notes
- `Platform.Web` must not reference `Platform.Auth` (`Platform.Auth` depends on it). Give `Platform.Web` a small extension point that `Platform.Auth` implements; keep it internal to the building blocks if possible.
- Ids only: never the tenant key, locale, or any other claim value.
## Acceptance criteria
- [ ] Logs written during an authenticated request carry `TenantId` and `UserId` scope values; a user without tenant has only `UserId`; anonymous requests have neither
- [ ] An unhandled exception in an authenticated request stores one error log row with `tenant_id` and `user_id`; in an anonymous request both are null
- [ ] `Platform.Web` has no reference to `Platform.Auth`
- [ ] Existing tests of `Platform.Web` still pass without authentication registered
## Verification
dotnet test tests/Platform.Web.Tests && dotnet test tests/Platform.Auth.Tests
## Out of scope
- Tenant scope of background work (E03-T010)
- Error log query (E10)
