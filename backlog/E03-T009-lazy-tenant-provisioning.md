---
id: E03-T009
title: Lazy tenant schema provisioning
epic: E03
model: sonnet
commit: feat(multitenancy)
depends_on: [E03-T008]
---
## Goal
Provision and migrate the schema of a tenant on its first request, so that a new tenant works without any manual step. Later requests pay only an in-memory check.
## Context (read only these)
- docs/adr/0003-multitenancy.md (Decision)
- docs/conventions.md (Testing)
- src/BuildingBlocks/Platform.MultiTenancy/**
- src/BuildingBlocks/Platform.Testing/** (PostgreSQL fixture, fake JWT issuer)
- tests/Platform.MultiTenancy.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.MultiTenancy/**
- tests/Platform.MultiTenancy.Tests/**
## Notes
- Opt-in per DbContext, e.g. `AddTenantSchema<TContext>()`. Hosts without tenant schemas (the platform host) do not pay for it.
- Run it as middleware after authentication. Requests without tenant pass unchanged.
- Keep a set of ready schemas in memory; concurrent first requests of one tenant wait for one migration.
## Acceptance criteria
- [ ] The first request of a tenant creates and migrates its schema before the endpoint runs
- [ ] Later requests of that tenant do not query the database for provisioning (counting test)
- [ ] Ten concurrent first requests of one tenant run the migrator once
- [ ] A failed provisioning gives 500 with an error log entry, the schema is not marked ready, and the next request tries again
- [ ] A request without tenant does not touch provisioning
## Verification
dotnet test tests/Platform.MultiTenancy.Tests
## Out of scope
- Startup migration of existing tenants (E03-T010)
- Rejecting unknown or suspended tenants (E04)
