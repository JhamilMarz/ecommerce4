---
id: E04-T010
title: Tenant settings
epic: E04
model: sonnet
commit: feat(tenants)
depends_on: [E04-T007]
---
## Goal
Let a tenant admin read and change the settings of their own tenant: language, time zone and currencies (ADR-0008). They are the first endpoints with tenant permissions. Use the skill `new-slice`.
## Context (read only these)
- docs/adr/0008-i18n-time-currency.md
- docs/conventions.md (Naming, Vertical slice anatomy, Testing)
- docs/errors.md
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- tests/Platform.Auth.Tests/RequirePermissionTests.cs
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
- `GET` and `PUT /api/tenants/current/settings`; permissions `tenants.settings.read` and `tenants.settings.update`, as constants in the module. Feature folders `GetTenantSettings` and `UpdateTenantSettings`.
- The tenant comes only from `ICurrentUser.Tenant`, never from the request.
- Fields: `locale`, `timeZone`, `localCurrency`, `referenceCurrency`, all required in `PUT`. Share the rules with `CreateTenant`; do not copy them.
- The host has no `IPermissionSource` until E06, so tests register a fake one.
## Acceptance criteria
- [ ] `GET` gives 200 with the four fields; `PUT` gives 204 and the next `GET` shows the new values
- [ ] A user of tenant A never reads or changes tenant B (test with two tenants)
- [ ] Invalid values give 400 `GENERAL.VALIDATION` with the same field codes as `CreateTenant`, from one shared definition
- [ ] Without the permission: 403. Platform admin: 403. Anonymous: 401
- [ ] A tenant that is in the token but not in the table: 404 `TENANT.NOT_FOUND`
- [ ] The module `CLAUDE.md` lists both permissions, within 40 lines
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Permission manifest and real permission source (E06)
- Settings for other modules and products (E07, E09)
- Changing the tenant name
