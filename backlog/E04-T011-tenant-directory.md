---
id: E04-T011
title: Tenant directory for the migration runner
epic: E04
model: sonnet
commit: feat(multitenancy)
depends_on: []
---
## Goal
Let the startup migration runner also reach tenants that never used the product: they have no row in `public.tenant_schema_versions`, so today only their first request creates the schema. An optional `ITenantDirectory` gives the full list; products implement it over HTTP in E09.
## Context (read only these)
- docs/adr/0003-multitenancy.md (Decision)
- docs/conventions.md (Persistence, Testing)
- src/BuildingBlocks/Platform.MultiTenancy/**
- tests/Platform.MultiTenancy.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.MultiTenancy/**
- tests/Platform.MultiTenancy.Tests/**
## Notes
- Public interface with one method: `Task<IReadOnlyList<TenantInfo>> ListAsync(CancellationToken)`. The host registers it; nothing is registered by default.
- Recorded tenants go first: they have data and a deploy must upgrade them soonest.
- `CLAUDE.md` of the building block is at its limit of 40 lines: shorten something.
## Acceptance criteria
- [ ] With a directory, one pass covers recorded tenants and then the others of the directory, each tenant once (same id)
- [ ] A tenant that only the directory knows gets its schema and its version row
- [ ] The directory fails: `Error` log and `IErrorLog` entry, and the recorded tenants are still migrated
- [ ] Same id with another key, or same key with another id: that tenant of the directory is skipped with a `Warning` (ids only)
- [ ] Without a directory the behavior does not change: the existing tests pass unmodified
- [ ] Shutdown while the directory answers stops the runner without errors
- [ ] `CLAUDE.md` documents the interface, within 40 lines
## Verification
dotnet test tests/Platform.MultiTenancy.Tests
## Out of scope
- Endpoint `/internal/tenants` and its HTTP client (E09)
- Periodic runs
