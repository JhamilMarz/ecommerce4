---
id: E03-T005
title: Permission check with cache
epic: E03
model: sonnet
commit: feat(auth)
depends_on: [E03-T003]
---
## Goal
Answer "does the current user have permission `x.y.z`" without a call per request: the role → permissions map of each tenant comes from an `IPermissionSource` and is cached in memory with `HybridCache` for 5 minutes (ADR-0002). The Access module implements the source in the platform (E06) and products call the platform over HTTP (E09).
## Context (read only these)
- docs/adr/0002-authentication-authorization.md
- docs/architecture.md (Request flow and authorization)
- docs/conventions.md (General, Naming, Testing)
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Auth.Tests/**
- Directory.Packages.props
## Allowed paths
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Auth.Tests/**
- Directory.Packages.props
## Notes
- Package `Microsoft.Extensions.Caching.Hybrid` (MIT, Microsoft), memory only: no L2 until the Redis trigger (roadmap).
- `IPermissionSource` is public: given a tenant id, it returns role id → set of permissions. Cache key per tenant id.
- A missing source is a host bug: resolving the check without one throws `InvalidOperationException` naming `IPermissionSource`.
## Acceptance criteria
- [ ] A user whose roles map to `x.y.z` has the permission; other permissions, unknown role ids and users without tenant do not
- [ ] Within the TTL, a second check of the same tenant does not call the source (counting fake)
- [ ] TTL is 5 minutes by default, set by option `Platform:Auth:PermissionCacheTtl`; a test proves the value given to the cache
- [ ] Concurrent first checks of one tenant call the source once
- [ ] Tenants have separate entries
- [ ] A source exception propagates and is not cached; the next check calls the source again
- [ ] A permission name that does not match `<module>.<resource>.<action>` (lowercase) throws `ArgumentException`
## Verification
dotnet test tests/Platform.Auth.Tests
## Out of scope
- Endpoint extensions `RequirePermission` and `RequirePlatformAdmin` (E03-T006)
- In-process source of the Access module (E06); HTTP source and client credentials token (E09)
- Event-based cache invalidation (ADR-0002, only if needed)
