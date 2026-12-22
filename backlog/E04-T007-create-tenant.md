---
id: E04-T007
title: Create tenant (golden slice)
epic: E04
model: opus
commit: feat(tenants)
depends_on: [E04-T006]
---
## Goal
Let the platform admin create a tenant with its Keycloak organization. This is the **golden slice**: every later feature of the platform copies its structure, names and tests, so clarity matters more than speed.
## Context (read only these)
- docs/adr/0003-multitenancy.md
- docs/adr/0004-cqrs-mediator-result.md
- docs/adr/0008-i18n-time-currency.md
- docs/conventions.md
- docs/errors.md
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.SharedKernel/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- src/BuildingBlocks/Platform.Web/Messaging/ValidationFailureMapper.cs
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- src/Host/Platform.Host/Program.cs
- tests/Platform.Host.Tests/HostFactory.cs
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/**
## Notes
- `POST /api/tenants`, `.RequirePlatformAdmin()`. Body: `key`, `name`, `locale`, `timeZone`, `localCurrency`, `referenceCurrency` (optional, `USD`). Response: `id` and `key`.
- Order (ADR-0003): look for the key in the database, ensure the organization, insert the tenant with that id. If the insert fails, the organization stays and the next attempt with the same key adopts it. No compensation code.
- Two requests can pass the first check: a violation of the unique index or the primary key is the same conflict, not a 500.
- Supported locales: `es`, `en`. Time zone: a valid IANA id. Currency: three capital letters; the ISO 4217 catalog comes in E07.
- The endpoint test starts the real host and replaces only the HTTP handler of Keycloak.
## Acceptance criteria
- [ ] Valid body: 201, `Location: /api/tenants/<id>`, and a row with status `active` and the organization id as `id`
- [ ] Existing key: 409 `TENANT.KEY_TAKEN`, without a call to Keycloak
- [ ] Two parallel requests with one key: one 201, one 409, one row
- [ ] Insert fails after the organization exists: 500; the same request later gives 201 with the id of that organization
- [ ] Invalid body: 400 `GENERAL.VALIDATION`, with field codes checked by a table-driven test for every field
- [ ] Anonymous: 401. Tenant user: 403
- [ ] Logs one `Information` event with the tenant id, without the name
- [ ] The slice has only the two files of docs/conventions.md; the module `CLAUDE.md` names it as golden slice and lists the error codes, within 40 lines
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests && dotnet test tests/Platform.Host.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Event `TenantCreated` (E08), base roles of the tenant (E06)
- Tenant schemas: products create them on first use
- First tenant admin user (E05)
