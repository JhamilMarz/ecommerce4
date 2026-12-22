---
id: C-021
title: Serialize status changes of a tenant
epic: changes
model: sonnet
commit: fix(tenants)
depends_on: [E04-T013]
---
## Goal
Parallel suspend and activate of one tenant can leave the Keycloak organization and the stored status different, and parallel identical requests can log the change twice. Serialize status changes per tenant: lock the tenant row (`SELECT ... FOR UPDATE`) in a transaction that covers the Keycloak call and the save. A concurrency token is not enough, because the request that finds the status already set writes nothing.
## Context (read only these)
- src/Modules/Tenants/Platform.Modules.Tenants/CLAUDE.md
- src/Modules/Tenants/Platform.Modules.Tenants/Features/SuspendTenant/SuspendTenant.cs
- src/Modules/Tenants/Platform.Modules.Tenants/Features/ActivateTenant/ActivateTenant.cs
- tests/Platform.Modules.Tenants.Tests/Features/StatusChangeDoubles.cs
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
## Acceptance criteria
- [ ] A test holds one status change inside the Keycloak call, starts the opposite one, and the organization state and the stored status agree at the end
- [ ] Two parallel identical requests log the change once
- [ ] A failing Keycloak call leaves the status unchanged and releases the lock
- [ ] The module `CLAUDE.md` states the rule in at most 40 lines
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests
## Out of scope
- Settings updates, audit of status changes (E08)
