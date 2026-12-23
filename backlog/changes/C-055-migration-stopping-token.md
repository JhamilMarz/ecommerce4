---
id: C-055
title: Stop a shared tenant migration when the host stops
epic: changes
model: sonnet
commit: fix(multitenancy)
depends_on: [E05-T011]
---
## Goal
`TenantSchemaProvisioner` runs the shared migration with `CancellationToken.None` and the command timeout is 0, so a stuck lock holder or blocked DDL leaves the run pending for ever, and later requests of the tenant join it. Tie the run to the stopping token of the host. A request token still ends only the wait of its caller.
## Context (read only these)
- src/BuildingBlocks/Platform.MultiTenancy/CLAUDE.md
- src/BuildingBlocks/Platform.MultiTenancy/TenantSchemaProvisioner.cs
- src/BuildingBlocks/Platform.MultiTenancy/MultiTenancyExtensions.cs
- docs/conventions.md (Persistence)
## Allowed paths
- src/BuildingBlocks/Platform.MultiTenancy/**
- tests/Platform.MultiTenancy.Tests/**
## Acceptance criteria
- [ ] Host stopping cancels a running shared migration; a later call starts a new run
- [ ] A cancelled caller does not cancel the run of other callers
- [ ] Tests prove both
## Verification
dotnet test tests/Platform.MultiTenancy.Tests
## Out of scope
- An upper time limit for migrations
