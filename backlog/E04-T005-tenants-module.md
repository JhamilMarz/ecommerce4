---
id: E04-T005
title: Tenants module with the tenant entity
epic: E04
model: sonnet
commit: feat(tenants)
depends_on: [E04-T002]
---
## Goal
Create the module `Tenants`, the first platform module, with the `Tenant` entity, its table and its first migration, and register it in the host. Use the skills `new-module` and `add-migration`. The features of the epic build on it.
## Context (read only these)
- docs/architecture.md (Module anatomy, Data)
- docs/conventions.md (Naming, Persistence, Testing)
- docs/adr/0003-multitenancy.md
- docs/adr/0008-i18n-time-currency.md
- docs/errors.md (Code naming)
- src/BuildingBlocks/Platform.Persistence/CLAUDE.md
- src/BuildingBlocks/Platform.MultiTenancy/TenantInfo.cs
- src/BuildingBlocks/Platform.SharedKernel/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/**
- Platform.slnx
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/**
- Platform.slnx
- Directory.Packages.props
## Notes
- Table `tenants.tenants`: `id` uuid (the Keycloak organization id, never generated here), `key` varchar(30) unique, `name` varchar(200), `status` varchar(20) (`active`, `suspended`), `locale`, `time_zone`, `local_currency` and `reference_currency` char(3), `created_at` timestamptz.
- Explicit column names in the entity configuration; no naming package.
- The entity protects its rules: creation, `Suspend`, `Activate` and `ChangeSettings` are methods, setters are private, the key never changes. Validity of the key: `TenantInfo.IsValidKey`.
- The DbContext is internal, so `dotnet ef` needs a design-time factory in the module.
## Acceptance criteria
- [ ] The three projects are in `Platform.slnx`; `new TenantsModule()` is in the module list of the host
- [ ] The first migration creates the table with the columns above, `timestamptz`, primary key and unique index on `key`, all in schema `tenants`
- [ ] Integration test: the migration runs on an empty database, a tenant is stored and read back, and a second tenant with the same key violates the unique index
- [ ] Unit tests: `Suspend` and `Activate` are idempotent; an empty id, an invalid key or an empty name throws `ArgumentException`
- [ ] Host test: with a `Platform` database the host starts, the table exists and `/health/ready` becomes 200
- [ ] The command in the module `CLAUDE.md` adds a migration from a clean checkout after `dotnet tool restore`; the file has at most 40 lines and golden slice `none yet`
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests && dotnet test tests/Platform.Host.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Endpoints (E04-T007 and later)
- Keycloak (E04-T006)
- Permission manifest (E06), audit of the status (E08)
