---
id: E04-T009
title: Suspend and activate a tenant
epic: E04
model: sonnet
commit: feat(tenants)
depends_on: [E04-T007]
---
## Goal
Let the platform admin suspend a tenant, so that its users lose access within the lifetime of an access token, and activate it again. Use the skill `new-slice`.
## Context (read only these)
- docs/adr/0003-multitenancy.md (Decision)
- docs/errors.md
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- tests/Platform.Host.Tests/PlatformApi.cs
- tests/Platform.Host.Tests/FakeKeycloak.cs
- tests/Platform.Host.Tests/Tenants/**
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- tests/Platform.Host.Tests/**
## Notes
- `POST /api/tenants/{id:guid}/suspend` and `/activate`, `.RequirePlatformAdmin()`, no body. Two feature folders: `SuspendTenant` and `ActivateTenant`.
- Checked on Keycloak 26.8.2: with the organization disabled, a refresh fails with `invalid_grant` and a new login gives a token without `organization`, so `ICurrentUser.Tenant` is null. No service needs a check per request.
- Keycloak first, then the database. Both steps are idempotent: after a partial failure the admin repeats the request.
## Acceptance criteria
- [ ] Suspend: 204, organization disabled, status `suspended`. Activate: 204, organization enabled, status `active`
- [ ] Repeating either request gives 204 and still checks the organization, so it repairs a partial failure
- [ ] Keycloak fails: 500 and the status does not change
- [ ] Unknown id: 404 `TENANT.NOT_FOUND`, without a call to Keycloak
- [ ] Anonymous 401 and tenant user 403 on both endpoints
- [ ] One `Information` event with the tenant id per change of status, none when nothing changed
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Audit of the status (E08)
- Deleting a tenant and its data (no requirement yet)
- Test against a real Keycloak (E04-T012)
