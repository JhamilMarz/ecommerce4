---
id: E04-T002
title: Module DbContext registration and startup migrations
epic: E04
model: opus
commit: feat(persistence)
depends_on: []
---
## Goal
Create the building block `Platform.Persistence` with one method that registers the DbContext of a platform module and migrates its schema at startup (ADR-0013). Every module of the next epics uses it, so that no module repeats connection, history table and migration code.
## Context (read only these)
- docs/adr/0013-module-schema-migrations.md
- docs/architecture.md (Repository layout, Data)
- docs/conventions.md (Persistence, Hosting, Logging, Testing)
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Web/ErrorLog/ErrorLogSchemaInitializer.cs
- src/BuildingBlocks/Platform.Web/Health/**
- src/BuildingBlocks/Platform.MultiTenancy/Platform.MultiTenancy.csproj
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- tests/Platform.MultiTenancy.Tests/NotesDbContext.cs
- Platform.slnx
- Directory.Packages.props
- .editorconfig
## Allowed paths
- src/BuildingBlocks/Platform.Persistence/**
- tests/Platform.Persistence.Tests/**
- Platform.slnx
- Directory.Packages.props
- .editorconfig
- .config/dotnet-tools.json
- docs/conventions.md
## Notes
- Usage: `services.AddModuleDbContext<TContext>(configuration, "tenants")`; connection string `Platform`. The history table goes in the module schema.
- Local tool `dotnet-ef` 10.x in `.config/dotnet-tools.json`; pin `Microsoft.EntityFrameworkCore.Design` 10.x (MIT) for the modules. The global tool on the machine is version 8.
- EF Core generates migration files with another code style: mark `**/Migrations/*.cs` as generated code in `.editorconfig`.
- Advisory lock: one-key bigint `2817640915523378164`, one for all modules; add it to the registry of docs/conventions.md.
## Acceptance criteria
- [ ] Project and test project exist and are in `Platform.slnx`
- [ ] At startup the schema is created and pending migrations are applied in the background; the host starts without waiting
- [ ] Two hosts that start at the same time on one empty database both finish without errors
- [ ] Database down: a `Warning` without connection data, new attempts with a delay driven by `TimeProvider`, and success without a restart when the database returns
- [ ] Missing or empty connection string: one `Warning`, no attempts, and the host starts
- [ ] A migration that fails for another reason is logged at `Error`, recorded with `IErrorLog` and tried again
- [ ] `/health/ready` answers 503 until every module schema is migrated, and never waits longer than its timeout
- [ ] Two module DbContexts in one database keep separate schemas and history tables
- [ ] `CLAUDE.md` of at most 40 lines, with the command that adds a migration
## Verification
dotnet test tests/Platform.Persistence.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Audit interceptor and outbox (E08)
- Tenant schemas (`Platform.MultiTenancy`)
- Paging (E04-T003)
