---
id: E03-T010
title: Tenant migration runner at startup
epic: E03
model: sonnet
commit: feat(multitenancy)
depends_on: [E03-T009]
---
## Goal
At startup, migrate every tenant schema listed in `public.tenant_schema_versions` in the background, so that a deploy upgrades existing tenants without waiting for their first request.
## Context (read only these)
- docs/adr/0003-multitenancy.md (Decision, Consequences)
- docs/adr/0007-logging-tracing.md
- docs/conventions.md (Logging, Testing)
- src/BuildingBlocks/Platform.Web/CLAUDE.md (`IErrorLog`, `PlatformService`)
- src/BuildingBlocks/Platform.MultiTenancy/**
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- tests/Platform.MultiTenancy.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.MultiTenancy/**
- tests/Platform.MultiTenancy.Tests/**
## Notes
- `BackgroundService`, one pass at startup, one tenant at a time: resource efficiency first.
- It shares the migrator, its locks and the ready set with lazy provisioning.
- Each tenant runs in a new DI scope with the tenant set explicitly, and in a log scope with `TenantId`.
- Option `Platform:MultiTenancy:MigrateOnStartup`, default true.
## Acceptance criteria
- [ ] Three tenants at an old version are all upgraded and marked ready
- [ ] If one tenant fails, the others are still upgraded; the failure is recorded with `IErrorLog` including the tenant id and logged at `Error`; the service keeps running
- [ ] The host answers requests while the runner works; a request of a tenant not yet migrated is provisioned lazily without conflict
- [ ] Shutdown stops the runner between tenants without errors
- [ ] With the option false, nothing runs
## Verification
dotnet test tests/Platform.MultiTenancy.Tests
## Out of scope
- Periodic runs and tenant lists from the Tenants module (only if needed)
- Product host wiring (E09)
