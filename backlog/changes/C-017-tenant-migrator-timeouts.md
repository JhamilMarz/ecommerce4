---
id: C-017
title: Tenant migrator has no command timeout; clean up runner tests
epic: changes
model: sonnet
commit: fix(multitenancy)
depends_on: [E04-T013]
---
## Goal
`TenantSchemaMigrator` waits for `pg_advisory_lock` and runs tenant migrations with the default Npgsql command timeout (30 s), so a longer migration fails on every attempt, and so does an instance waiting that long for another one. Use no command timeout for the lock and the migrations, also in lazy provisioning inside a request (the cancellation token of the call still cancels), as `ModuleSchemaMigrator` does. Also clean two leftovers in the runner tests.
## Context (read only these)
- src/BuildingBlocks/Platform.MultiTenancy/CLAUDE.md
- src/BuildingBlocks/Platform.MultiTenancy/TenantSchemaMigrator.cs
- src/BuildingBlocks/Platform.Persistence/ModuleSchemaMigrator.cs (command timeouts)
- tests/Platform.MultiTenancy.Tests/TenantMigrationRunnerTests.cs
## Allowed paths
- src/BuildingBlocks/Platform.MultiTenancy/**
- tests/Platform.MultiTenancy.Tests/**
## Acceptance criteria
- [ ] The lock wait and the migration commands run with command timeout 0; the unlock keeps a finite timeout
- [ ] A test with a connection string of `Command Timeout=1` shows that a migration, and a lock wait, longer than that succeed
- [ ] The `CLAUDE.md` of the block states it in at most 40 lines
- [ ] `FakeDirectory.Tenants`, assigned and never read, is removed
- [ ] The comment of the shutdown test says `StopAsync` waits only if the blocked migrator honours the stopping token
## Verification
dotnet test tests/Platform.MultiTenancy.Tests
## Out of scope
- `ModuleSchemaMigrator`, TCP keepalive (E11)
