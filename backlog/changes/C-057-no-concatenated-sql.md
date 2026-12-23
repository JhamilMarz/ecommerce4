---
id: C-057
title: Fail on concatenated SQL
epic: changes
model: sonnet
commit: test(security)
depends_on: [E05-T011]
---
## Goal
CA2100 is an error, yet the build accepts the concatenated `CommandText` of `TenantSearchPathInterceptor` (safe there: validated, quoted schema). Add a test that reads the sources under `src/` and fails on SQL built by concatenation or interpolation, plus an injection test of the tenant search (ASVS V1.2.4).
## Context (read only these)
- src/BuildingBlocks/Platform.MultiTenancy/TenantSearchPathInterceptor.cs
- tests/Platform.Testing.Tests/RepositoryTests.cs
- tests/Platform.Host.Tests/Tenants/GetAndListTenantsEndpointTests.cs
- docs/security/asvs/V01.md
## Allowed paths
- tests/Platform.Testing.Tests/**
- tests/Platform.Host.Tests/Tenants/**
- docs/security/asvs/V01.md
## Acceptance criteria
- [ ] The test fails on a sample of each form (`CommandText`, `ExecuteSqlRaw`, `FromSqlRaw`, `NpgsqlCommand`) and passes on `src/`
- [ ] Each accepted place is listed with its reason; migrations are left out
- [ ] A tenant search with quotes and SQL text returns no extra row and no error
- [ ] ASVS V1.2.4 has its real state and proof
## Verification
dotnet test tests/Platform.Testing.Tests --filter "FullyQualifiedName~RepositoryTests"
## Out of scope
- Architecture tests, code under `src/`
