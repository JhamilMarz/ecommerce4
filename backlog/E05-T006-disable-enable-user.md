---
id: E05-T006
title: Disable and enable a user
epic: E05
model: sonnet
commit: feat(identity)
depends_on: [E05-T005]
---
## Goal
Let a tenant user with permission take away the access of another user of the tenant within the lifetime of an access token, and give it back. Use the skill `new-slice`.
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
## Allowed paths
- src/Modules/Identity/**
- tests/Platform.Modules.Identity.Tests/**
- tests/Platform.Host.Tests/**
## Notes
- `POST /api/identity/users/{id:guid}/disable` and `/enable`, permission `identity.users.update`, no body. Two feature folders.
- Checked on Keycloak 26.8.2: `PUT users/{id}` with only `{"enabled": false}` keeps the other fields; login and refresh then fail. After enabling, an old refresh token works again, unless `POST users/{id}/logout` ended the sessions. So disable first, then log out.
## Acceptance criteria
- [ ] Disable: 204, user disabled and sessions ended. Enable: 204, user enabled
- [ ] Repeating either gives 204; repeating disable logs out again, so it repairs a partial failure
- [ ] The caller disables themselves: 422 `IDENTITY.CANNOT_DISABLE_SELF`, without a change
- [ ] Unknown id or user of another tenant: 404 `IDENTITY.USER_NOT_FOUND`, without a write to Keycloak
- [ ] Anonymous 401, without the permission 403 and platform admin 403 on both endpoints
- [ ] One `Information` event with the user id per change of state
## Verification
dotnet test tests/Platform.Modules.Identity.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Protecting the last administrator of a tenant (E06)
- Deleting a user (no requirement yet)
