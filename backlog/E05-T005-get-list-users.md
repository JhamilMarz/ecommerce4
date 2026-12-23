---
id: E05-T005
title: Get and list the users of the tenant
epic: E05
model: sonnet
commit: feat(identity)
depends_on: [E05-T004]
---
## Goal
Let a tenant user with permission see the users of their own tenant. Use the skill `new-slice`.
## Context (read only these)
- docs/adr/0015-user-management.md
- docs/errors.md
- src/Modules/Identity/Platform.Modules.Identity/CLAUDE.md
- src/Modules/Identity/Platform.Modules.Identity/IdentityModule.cs
- src/Modules/Identity/Platform.Modules.Identity/Users/**
- src/Modules/Identity/Platform.Modules.Identity/Domain/**
- src/Modules/Identity/Platform.Modules.Identity/Features/InviteUser/**
- tests/Platform.Modules.Identity.Tests/Features/InviteUser/**
- tests/Platform.Host.Tests/PlatformApi.cs
- tests/Platform.Host.Tests/FakeKeycloak.cs
- tests/Platform.Host.Tests/Identity/InviteUserEndpointTests.cs
- src/Modules/Tenants/Platform.Modules.Tenants/Features/ListTenants/**
- src/BuildingBlocks/Platform.Persistence/PageRequest.cs
## Allowed paths
- src/Modules/Identity/**
- tests/Platform.Modules.Identity.Tests/**
- tests/Platform.Host.Tests/**
## Notes
- `GET /api/identity/users/{id:guid}` and `GET /api/identity/users?search=&page=&pageSize=`, permission `identity.users.read`. Two feature folders: `GetUser` and `ListUsers`.
- Keycloak cannot count search results, so the response is `items`, `page`, `pageSize`, `hasMore` and has no `total` (ADR-0015). Reuse `IPageRequest` and `AddPageRequestRules`, not `Page<T>`.
## Acceptance criteria
- [ ] Get: 200 with every field of `FindAsync`; unknown id and id of a user of another tenant: the same 404 `IDENTITY.USER_NOT_FOUND`
- [ ] List: only users of the tenant of the caller, proven by a test with two tenants; `hasMore` is right on the last full page
- [ ] `search` over 200 characters and a page out of range give 400 with the field code
- [ ] Anonymous 401, without the permission 403 and platform admin 403 on both endpoints
## Verification
dotnet test tests/Platform.Modules.Identity.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Users of any tenant for the platform admin (no requirement yet)
- Roles in the list (E06)
