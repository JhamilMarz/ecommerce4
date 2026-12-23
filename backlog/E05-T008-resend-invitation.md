---
id: E05-T008
title: Send the invitation of a user again
epic: E05
model: sonnet
commit: feat(identity)
depends_on: [E05-T007]
---
## Goal
An invitation expires or its email fails. Let a tenant user with permission send it again. Use the skill `new-slice`.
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
- `POST /api/identity/users/{id:guid}/invitation`, permission `identity.users.invite`, no body.
- Checked on Keycloak 26.8.2: the email call gives 400 for a disabled user.
## Acceptance criteria
- [ ] Pending user: 204 and one email request with the client, redirect and lifetime of the options
- [ ] User who already accepted: 422 `IDENTITY.INVITATION_ACCEPTED`. Disabled user: 422 `IDENTITY.USER_DISABLED`. Neither calls the email endpoint
- [ ] Unknown id or user of another tenant: 404 `IDENTITY.USER_NOT_FOUND`
- [ ] The email fails: 500, and the user stays pending
- [ ] Anonymous 401, without the permission 403, platform admin 403
## Verification
dotnet test tests/Platform.Modules.Identity.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Limit of requests per user (rate limiting, planned in docs/architecture.md)
- Reset of a forgotten credential
