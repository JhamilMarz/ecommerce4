---
id: E05-T007
title: Update the profile of a user
epic: E05
model: sonnet
commit: feat(identity)
depends_on: [E05-T006]
---
## Goal
Let a tenant user with permission correct the names, the language and the time zone of a user of the tenant. Language and time zone become the claims `locale` and `zoneinfo`. Use the skill `new-slice`.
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
- `PUT /api/identity/users/{id:guid}`, permission `identity.users.update`. Body: `firstName`, `lastName`, `locale`, `timeZone`, with the rules of `InviteUser`; share them, do not copy them.
- `PUT users/{id}` with `attributes` replaces all of them: read the user, change the two values and send the rest back. Losing `roles` would take away the permissions of the user.
## Acceptance criteria
- [ ] 200 or 204 as `UpdateTenantSettings` does; the new values are read back
- [ ] A test proves that attributes the platform does not change, `roles` among them, keep their values
- [ ] The email in the body is not accepted as a change
- [ ] Invalid body: 400 `GENERAL.VALIDATION` with field codes
- [ ] Unknown id or user of another tenant: 404 `IDENTITY.USER_NOT_FOUND`, without a write
- [ ] Anonymous 401, without the permission 403, platform admin 403
## Verification
dotnet test tests/Platform.Modules.Identity.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Changing the email
- Users who edit their own profile: the account pages of Keycloak do it
