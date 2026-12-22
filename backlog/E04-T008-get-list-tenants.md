---
id: E04-T008
title: Get and list tenants
epic: E04
model: sonnet
commit: feat(tenants)
depends_on: [E04-T003, E04-T007]
---
## Goal
Let the platform admin read one tenant and search the list. They are the first queries of the platform and the reference for later read features. Use the skill `new-slice`.
## Context (read only these)
- docs/conventions.md (Persistence, CQRS and results, Testing)
- docs/errors.md
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- tests/Platform.Host.Tests/PlatformApi.cs
- tests/Platform.Host.Tests/FakeKeycloak.cs
- tests/Platform.Host.Tests/Tenants/**
- src/BuildingBlocks/Platform.Persistence/CLAUDE.md
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- tests/Platform.Host.Tests/**
## Notes
- `GET /api/tenants/{id:guid}` and `GET /api/tenants?search=&status=&page=&pageSize=`, both `.RequirePlatformAdmin()`. Two feature folders: `GetTenant` and `ListTenants`.
- `search` finds part of the key or the name, ignoring case; escape `%`, `_` and the escape character, because keys contain `_`.
- Order by `key`, which is unique, so that pages are stable. Sequential scan is fine for about 1000 tenants: no extra index.
## Acceptance criteria
- [ ] Get: 200 with every field of the tenant; unknown id: 404 `TENANT.NOT_FOUND`
- [ ] List: 200 with a `Page` of `id`, `key`, `name`, `status`, `createdAt`
- [ ] `search` and `status` work alone and together; searching `_` finds only keys or names that contain it
- [ ] An unknown `status`, a `search` over 200 characters and a page out of range give 400 with the field code
- [ ] Both queries use `AsNoTracking` and select the DTO in the query
- [ ] Anonymous 401 and tenant user 403 on both endpoints
- [ ] The module `CLAUDE.md` names `ListTenants` as the example for queries, within 40 lines
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Rename or delete a tenant (no requirement yet)
- Tenants endpoint for products (E09)
