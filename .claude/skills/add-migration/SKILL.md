---
name: add-migration
description: Add an EF Core migration to a platform module schema or to the tenant schema of a product. Use when an entity or its configuration changes the database model, or when a task asks for a schema change.
---
# Add migration

Rules: [conventions.md](../../../docs/conventions.md) ("Persistence", "Naming") and [ADR-0003](../../../docs/adr/0003-multitenancy.md).

**Never edit, rename or delete an applied migration.** Treat every migration that is already on `main` as applied. To correct one, add a new migration.

1. Find the DbContext and decide which kind it is:

   | Kind | Database | Tables | Isolation |
   |---|---|---|---|
   | Module schema | `platform` | in the module's own schema | `tenant_id` column |
   | Tenant schema | product database | unqualified, no schema name | one schema `t_<tenant_key>` per tenant |

   If the DbContext does not exist and the task does not ask for it, stop and report it.
2. Change the entity and its configuration first. The migration is generated from the model.
3. Generate it, with a PascalCase name that says what changes (`AddTenantLocale`). Use the command in the module's `CLAUDE.md` if there is one; otherwise:
   ```
   dotnet ef migrations add <Name> --project <project with the DbContext> --context <DbContext> --output-dir Persistence/Migrations
   ```
   If the tool or the design-time setup is missing, report it. Do not write the migration or its snapshot by hand.
4. Review the generated `Up` and `Down`:
   - only the intended changes; a rename must not appear as drop and add, which loses data
   - names and column types follow the conventions
   - no reference to the schema of another module
5. Only for a **module schema**: every object is in the module's schema, and tenant-owned tables have `tenant_id`.
6. Only for a **tenant schema**:
   - No schema name anywhere, also not in raw SQL: `search_path` selects the tenant. This includes `__EFMigrationsHistory`: the tenant DbContext sets no `MigrationsHistoryTable` schema, so the history table lands in the tenant schema too.
   - The applied version is recorded by `ITenantSchemaMigrator` in `public.tenant_schema_versions`, not by the migration. Do not write that table from a migration.
   - It must be idempotent: the runner can repeat it after a partial failure.
   - It must be expand/contract compatible, because versions N and N+1 run at the same time. Add first (nullable or with a default); remove in a later release, when no running version uses the old shape.
   - Do not loop over tenants in the migration. The background runner applies it to each schema.
   - Rules of the tenant DbContext (unqualified tables, connection handling, pooling): [Platform.MultiTenancy CLAUDE.md](../../../src/BuildingBlocks/Platform.MultiTenancy/CLAUDE.md).
7. If the migration is wrong and is not on `main` yet, remove it with `dotnet ef migrations remove` (same options) and generate it again.
8. Test it against PostgreSQL through the module's integration tests, then run:
   ```
   python3 orchestrator/gate.py
   ```
