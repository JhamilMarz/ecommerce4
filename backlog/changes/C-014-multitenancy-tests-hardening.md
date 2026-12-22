---
id: C-014
title: Platform.MultiTenancy tests: close review gaps
epic: changes
model: sonnet
commit: test(multitenancy)
depends_on: [E03-T011]
---
## Goal
Reviewers of E03 found gaps in the Platform.MultiTenancy tests. The migration runner tests also use fixed waits that can be flaky on a slow machine. Close the gaps; production code changes only by one class comment.
## Context (read only these)
- src/BuildingBlocks/Platform.MultiTenancy/CLAUDE.md
- src/BuildingBlocks/Platform.MultiTenancy/TenantMigrationRunner.cs
- tests/Platform.MultiTenancy.Tests/TenantMigrationRunnerTests.cs
- tests/Platform.MultiTenancy.Tests/TenantSearchPathTests.cs
- tests/Platform.MultiTenancy.Tests/TenantSchemaProvisioningTests.cs
## Allowed paths
- tests/Platform.MultiTenancy.Tests/**
- src/BuildingBlocks/Platform.MultiTenancy/TenantMigrationRunner.cs
## Acceptance criteria
- [ ] The runner tests wait on signals, not on fixed `Task.Delay` of 200, 300 or 500 ms, for the "nothing happened" cases
- [ ] A runner test covers a failure while listing tenants: the host keeps running and the failure is recorded
- [ ] A test covers a failing `SET search_path` on the async open path, and one the async open without a tenant
- [ ] A test shows that a request cancelled while it waits on a shared provisioning run does not break the other waiters
- [ ] A test shows a connection string with a preset `Search Path` still ends up in the tenant schema
- [ ] The class comment of `TenantMigrationRunner` says that each tenant gets its own scope through `TenantSchemaMigrator`
## Verification
dotnet test tests/Platform.MultiTenancy.Tests
## Out of scope
- Other production code
