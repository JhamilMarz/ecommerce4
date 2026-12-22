---
id: E04-T006
title: Keycloak organizations of tenants
epic: E04
model: sonnet
commit: feat(tenants)
depends_on: [E04-T004, E04-T005]
---
## Goal
Let the Tenants module create, find, enable and disable the Keycloak organization of a tenant behind the internal interface `ITenantOrganizations`, so that the features do not know HTTP or Keycloak formats.
## Context (read only these)
- docs/adr/0003-multitenancy.md (Decision)
- docs/conventions.md (CQRS and results, Logging, Testing)
- src/Modules/Tenants/Platform.Modules.Tenants/CLAUDE.md
- src/Modules/Tenants/Platform.Modules.Tenants/TenantsModule.cs
- src/Modules/Tenants/Platform.Modules.Tenants/Platform.Modules.Tenants.csproj
- src/BuildingBlocks/Platform.Keycloak/CLAUDE.md
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/HostFactory.cs
- tests/Platform.Keycloak.Tests/**
- README.md (Getting started)
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/**
- README.md
## Notes
- Checked on Keycloak 26.8.2 (paths relative to the realm of the Admin API):
- `POST organizations` gives 201, an empty body and the id at the end of `Location`; an id in the body is ignored. A repeated name or alias gives 409.
- Search works on the name, never on the alias: `GET organizations?search=<text>&exact=true`. So send the tenant key as both `name` and `alias`, and the tenant name as `description` (ADR-0003).
- `PUT organizations/{id}` replaces the whole object: read it, change `enabled`, send it back. A different alias gives 400.
## Acceptance criteria
- [ ] `EnsureAsync(key, name)` returns the id of the new organization, or on 409 the id of the existing one whose alias is exactly the key; a 409 without such an organization throws
- [ ] `SetEnabledAsync(id, enabled)` keeps every other field, and sends no `PUT` when the value is already right
- [ ] Any other answer of Keycloak throws `HttpRequestException` with the status code, without the body
- [ ] Table-driven tests with a stub `HttpMessageHandler` check method, path, query and body of each call
- [ ] The host starts with `Platform:Keycloak` set: `appsettings.Development.json` has everything except the client credential, `HostFactory` uses fake values, and README explains the user secret and the environment variables
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Endpoints (E04-T007, E04-T009)
- Test against a real Keycloak (E04-T012)
- Members of an organization (E05)
