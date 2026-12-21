---
id: E03-T006
title: RequirePermission and RequirePlatformAdmin
epic: E03
model: sonnet
commit: feat(auth)
depends_on: [E03-T005]
---
## Goal
Let modules declare access per endpoint with `.RequirePermission("x.y.z")` and `.RequirePlatformAdmin()`, so that every endpoint states who may call it and failures give the standard 403.
## Context (read only these)
- docs/adr/0002-authentication-authorization.md
- docs/conventions.md (Naming, Vertical slice anatomy, Testing)
- docs/errors.md (Generic codes)
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Auth.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Auth.Tests/**
## Notes
- Tenant data and platform administration are separate: the platform admin has no tenant, so a `RequirePermission` endpoint denies them. Cross-tenant views use `RequirePlatformAdmin` endpoints.
- Use the permission check of E03-T005; no other cache.
## Acceptance criteria
- [ ] Both extensions work on an endpoint and on a route group
- [ ] `RequirePermission`: no token gives 401; a tenant user without the permission or a user without tenant gives 403 `GENERAL.FORBIDDEN`; with the permission, 200
- [ ] Several `RequirePermission` calls on one endpoint require all of them
- [ ] `RequirePlatformAdmin`: platform admin 200; tenant user 403; platform admin on a `RequirePermission` endpoint 403
- [ ] An invalid permission name throws when the endpoint is mapped, not on the first request
## Verification
dotnet test tests/Platform.Auth.Tests
## Out of scope
- Permission catalog and module manifests (E06)
- Menus filtered by permission (E06)
