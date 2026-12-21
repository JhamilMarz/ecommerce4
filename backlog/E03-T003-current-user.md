---
id: E03-T003
title: Current user and tenant from claims
epic: E03
model: sonnet
commit: feat(auth)
depends_on: [E03-T002]
---
## Goal
Expose the caller as a typed `ICurrentUser` read from the token claims: user id, tenant (key and id), role ids, locale, time zone and platform admin flag. Handlers, the permission check and tenant resolution read the user from here, never from raw claims.
## Context (read only these)
- docs/adr/0002-authentication-authorization.md
- docs/adr/0003-multitenancy.md (Decision)
- docs/architecture.md (Request flow and authorization)
- docs/conventions.md (General, Logging, Testing)
- src/BuildingBlocks/Platform.Auth/**
- src/BuildingBlocks/Platform.Testing/** (fake JWT issuer)
- tests/Platform.Auth.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Auth.Tests/**
## Notes
- `organization` is `{"<tenant key>": {"id": "<tenant id>"}}` (ADR-0003). The JWT handler may give it as one JSON string; parse it with `System.Text.Json`.
- Tenant key pattern: `[a-z0-9_]{3,30}` (ADR-0003). Zero organizations, more than one, malformed JSON, an invalid key or a missing or invalid id all mean "no tenant". Log such a token once per request at `Warning` with the user id only.
- Platform admin comes only from `realm_access.roles` containing `platform-admin`, never from `roles` (tenant role ids that a tenant admin manages).
- `roles` may be a JSON array or a single string.
## Acceptance criteria
- [ ] `ICurrentUser` is scoped and public: `IsAuthenticated`, `UserId` (Guid), `Tenant` (key and id, or null), `RoleIds`, `Locale`, `TimeZone`, `IsPlatformAdmin`
- [ ] An anonymous request gives `IsAuthenticated == false` and empty values, without exceptions
- [ ] A `sub` that is not a Guid gives 401 `GENERAL.UNAUTHORIZED`
- [ ] Table-driven tests cover every "no tenant" case of the Notes and a valid tenant
- [ ] `platform-admin` inside `roles` does not make the user a platform admin
- [ ] Tests use the fake JWT issuer through a test host
## Verification
dotnet test tests/Platform.Auth.Tests
## Out of scope
- Tenant and user ids in log scopes and error log (E03-T004)
- Permission checks (E03-T005)
- Schema name of the tenant (E03-T007)
