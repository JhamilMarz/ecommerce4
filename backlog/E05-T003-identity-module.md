---
id: E05-T003
title: Identity module with the user directory
epic: E05
model: sonnet
commit: feat(identity)
depends_on: [E05-T002]
---
## Goal
Create the module `Identity` and its internal interface `ITenantUsers`, which reads the users of a tenant from Keycloak, so that the features do not know HTTP or Keycloak formats. Use the skill `new-module`, without its schema step: the module has no table (ADR-0015).
## Context (read only these)
- docs/adr/0015-user-management.md
- docs/conventions.md (Naming, CQRS and results, Logging, Testing)
- src/BuildingBlocks/Platform.Keycloak/CLAUDE.md
- src/Modules/Tenants/Platform.Modules.Tenants/CLAUDE.md
- src/Modules/Tenants/Platform.Modules.Tenants/TenantsModule.cs
- src/Modules/Tenants/Platform.Modules.Tenants/Platform.Modules.Tenants.csproj
- src/Modules/Tenants/Platform.Modules.Tenants/Organizations/**
- tests/Platform.Modules.Tenants.Tests/TenantOrganizationsTests.cs
- tests/Platform.Modules.Tenants.Tests/Platform.Modules.Tenants.Tests.csproj
- src/Host/Platform.Host/**
- Platform.slnx
## Allowed paths
- src/Modules/Identity/**
- tests/Platform.Modules.Identity.Tests/**
- src/Host/Platform.Host/**
- Platform.slnx
## Notes
- Checked on Keycloak 26.8.2: `GET organizations/{tenant}/members/{user}` gives 404 for a user of another tenant and for an unknown tenant. It is the isolation check of every operation on one user.
- `GET organizations/{tenant}/members?search=&first=&max=` searches username, email and names, ignoring case. `members/count` ignores `search`: do not use it. Ask for one user more than the page to know if there is a next page.
- Folders: `Users/` for the interface and its Keycloak client, `Domain/` for errors and permissions; later tasks read them there.
- A pending user has the required action `UPDATE_PASSWORD`.
## Acceptance criteria
- [ ] `FindAsync(tenantId, userId)` returns id, email, first and last name, locale, time zone, enabled, pending and creation time, or null on 404
- [ ] `ListAsync(tenantId, search, page, pageSize)` returns the items and whether there are more; the offset cannot overflow
- [ ] Any other answer throws `HttpRequestException` with the status, without the body
- [ ] Table-driven tests with a stub `HttpMessageHandler` check method, path and escaped query of each call
- [ ] `new IdentityModule()` is in the module list, the three projects are in `Platform.slnx`, the host starts
- [ ] The module `CLAUDE.md` says that users live only in Keycloak and that every call takes the tenant id from `ICurrentUser`; at most 40 lines, golden slice `none yet`
## Verification
dotnet test tests/Platform.Modules.Identity.Tests && dotnet test tests/Platform.Host.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Endpoints (E05-T004 and later)
- Writing users (E05-T004, E05-T006, E05-T007)
