---
id: E03-T007
title: Tenant context and search_path interceptor
epic: E03
model: opus
commit: feat(multitenancy)
depends_on: [E03-T003]
---
## Goal
Create the `Platform.MultiTenancy` building block: an `ITenantContext` with the current tenant (id, key, schema `t_<key>`) from the current user, or set explicitly for background work, and a connection interceptor that runs `SET search_path` for that tenant. Product DbContexts then use one connection pool and one EF Core model for every tenant (ADR-0003).
## Context (read only these)
- docs/adr/0003-multitenancy.md
- docs/architecture.md (Repository layout, Data)
- docs/conventions.md (General, Persistence, Testing)
- src/BuildingBlocks/Platform.Auth/** (`ICurrentUser`)
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- Platform.slnx
- Directory.Packages.props
## Allowed paths
- src/BuildingBlocks/Platform.MultiTenancy/**
- tests/Platform.MultiTenancy.Tests/**
- Platform.slnx
- Directory.Packages.props
## Notes
- Package `Npgsql.EntityFrameworkCore.PostgreSQL` 10.x (PostgreSQL License): the EF Core provider of every DbContext of the platform.
- Build the schema name only from a validated key (`[a-z0-9_]{3,30}`) and quote it as an identifier.
- `search_path` is the tenant schema only, so an unqualified table never resolves to another schema.
- Npgsql resets session state when a connection returns to the pool. Prove it with a test; never set `No Reset On Close`.
- A connection opened without a tenant is a bug: throw, never fall back to a default schema.
## Acceptance criteria
- [ ] Project `Platform.MultiTenancy` and test project `Platform.MultiTenancy.Tests` exist and are in `Platform.slnx`
- [ ] In a request with a tenant token, `ITenantContext` gives tenant id, key and schema `t_<key>`; without tenant it is empty
- [ ] Background code sets the tenant explicitly in a new DI scope, without `HttpContext`
- [ ] Two DbContexts on the same connection string, tenants `a` and `b`, each read only rows of their own schema (Testcontainers)
- [ ] With `Max Pool Size=1`, a connection reused for another tenant uses the new schema, and the previous `search_path` is gone
- [ ] Opening a connection without tenant throws `InvalidOperationException` before any query runs
- [ ] One registration method adds the interceptor to a DbContext; there is no per-tenant connection string or model
## Verification
dotnet test tests/Platform.MultiTenancy.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Creating and migrating tenant schemas (E03-T008)
- Tenant lifecycle and suspension (E04)
