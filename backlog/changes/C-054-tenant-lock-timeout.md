---
id: C-054
title: Answer a long tenant lock wait with an error code
epic: changes
model: sonnet
commit: fix(tenants)
depends_on: [C-050]
---
## Goal
Suspend and activate hold the tenant row lock during the Keycloak call (10 s per attempt, maybe repeated). A queued request waits until the command timeout (30 s) and answers 500. Set an explicit lock timeout and map it to an error code.
## Context (read only these)
- src/Modules/Tenants/Platform.Modules.Tenants/CLAUDE.md
- src/Modules/Tenants/Platform.Modules.Tenants/Persistence/TenantLocking.cs
- src/Modules/Tenants/Platform.Modules.Tenants/Features/SuspendTenant/SuspendTenant.cs
- src/Modules/Tenants/Platform.Modules.Tenants/Domain/TenantsErrors.cs
- docs/errors.md
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- tests/Platform.Host.Tests/**
## Acceptance criteria
- [ ] A status or settings change that cannot lock the row within the timeout → 409 `TENANT.BUSY`, listed in the module `CLAUDE.md`
- [ ] The timeout is shorter than the command timeout
- [ ] A test holds the lock and proves the answer
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests
## Out of scope
- Moving the Keycloak call out of the transaction
