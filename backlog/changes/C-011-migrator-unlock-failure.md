---
id: C-011
title: Tenant schema migrator: unlock failure must not hide the migration error
epic: changes
model: sonnet
commit: fix(multitenancy)
depends_on: [E03-T011]
---
## Goal
In `TenantSchemaMigrator`, the `finally` that releases the advisory lock can throw when the connection broke during a failed migration. That exception hides the original migration exception. A broken session releases the lock anyway. Catch and log the unlock failure instead. Also explain in a comment that two schemas can collide on the 32-bit `hashtext` lock key, which only adds waiting.
## Context (read only these)
- src/BuildingBlocks/Platform.MultiTenancy/TenantSchemaMigrator.cs
- tests/Platform.MultiTenancy.Tests/TenantSchemaMigratorTests.cs
## Allowed paths
- src/BuildingBlocks/Platform.MultiTenancy/TenantSchemaMigrator.cs
- tests/Platform.MultiTenancy.Tests/TenantSchemaMigratorTests.cs
## Acceptance criteria
- [ ] When the migration fails and the unlock then fails too, the caller gets the migration exception; a test shows it
- [ ] The unlock failure is logged at `Warning` with the schema name, with a `[LoggerMessage]` method and no exception message content beyond the type
- [ ] When the migration succeeds and the unlock fails, the call still succeeds and the failure is logged
- [ ] A comment states the hash collision effect
## Verification
dotnet test tests/Platform.MultiTenancy.Tests --filter "FullyQualifiedName~TenantSchemaMigrator"
## Out of scope
- Changing the lock key scheme
