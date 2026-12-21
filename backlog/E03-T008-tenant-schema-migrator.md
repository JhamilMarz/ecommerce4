---
id: E03-T008
title: Tenant schema migrator
epic: E03
model: opus
commit: feat(multitenancy)
depends_on: [E03-T007]
---
## Goal
Add a migrator that creates the schema `t_<key>` of a tenant when missing and applies the pending EF Core migrations of a product DbContext to it, recording the version in `public.tenant_schema_versions`. Lazy provisioning (E03-T009) and the startup runner (E03-T010) both use it.
## Context (read only these)
- docs/adr/0003-multitenancy.md
- docs/architecture.md (Data)
- docs/conventions.md (Persistence, Testing)
- .claude/skills/add-migration/SKILL.md
- src/BuildingBlocks/Platform.MultiTenancy/**
- src/BuildingBlocks/Platform.Web/ErrorLog/ErrorLogSchemaInitializer.cs (advisory lock pattern)
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- tests/Platform.MultiTenancy.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.MultiTenancy/**
- tests/Platform.MultiTenancy.Tests/**
## Notes
- Tenant migrations have no default schema: with the `search_path` of the tenant, tables and `__EFMigrationsHistory` land in the tenant schema.
- `public.tenant_schema_versions`: tenant id, tenant key, schema name, DbContext name, last migration id, `migrated_at` (`timestamptz`). One row per schema and DbContext. Create it with idempotent SQL under an advisory lock.
- One advisory lock per schema, so two instances never migrate the same schema at the same time.
- If the recorded last migration equals the latest migration of the DbContext, skip without DDL.
- The test project holds a small DbContext with two migrations.
## Acceptance criteria
- [ ] A new tenant gets its schema, the tables of the DbContext inside it, and a version row
- [ ] A second run makes no DDL and does not open the migrations of EF Core
- [ ] Parallel runs for one tenant finish without errors and apply each migration once
- [ ] A tenant at the first migration gets only the second one
- [ ] If a migration fails, the exception propagates, the version row is not advanced, and a later run completes
- [ ] `migrated_at` comes from `TimeProvider`
## Verification
dotnet test tests/Platform.MultiTenancy.Tests
## Out of scope
- When the migrator runs (E03-T009, E03-T010)
- Contract steps of expand/contract changes (each product decides)
- Deleting tenant schemas (E04)
