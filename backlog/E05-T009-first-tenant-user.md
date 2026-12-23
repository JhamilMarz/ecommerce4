---
id: E05-T009
title: Let the platform admin invite the first user of a tenant
epic: E05
model: sonnet
commit: feat(identity)
depends_on: [E05-T008]
---
## Goal
A new tenant has no users, so nobody can invite the first one. The platform admin does it. Use the skill `new-slice`.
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
- docs/adr/0003-multitenancy.md (Decision)
## Allowed paths
- src/Modules/Identity/**
- tests/Platform.Modules.Identity.Tests/**
- tests/Platform.Host.Tests/**
## Notes
- `POST /api/identity/tenants/{tenantId:guid}/users`, `.RequirePlatformAdmin()`, same body and response as `InviteUser`. Share the code of the invitation; do not copy the handler.
- The tenant id is the organization id, so Keycloak answers whether the tenant exists. Check it before creating the user. No reference to the Tenants module.
## Acceptance criteria
- [ ] 201 as `InviteUser`, and the user belongs to the tenant of the route
- [ ] Unknown tenant: 404 `IDENTITY.TENANT_NOT_FOUND`, and no user is created
- [ ] Suspended tenant: 422 `IDENTITY.TENANT_SUSPENDED`, and no user is created
- [ ] Email taken, failed email and repeated request behave as in `InviteUser`
- [ ] Anonymous 401; tenant user 403, also one with `identity.users.invite`
## Verification
dotnet test tests/Platform.Modules.Identity.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Role of the first user (E06): until then the user has no permissions
- Listing users of any tenant
