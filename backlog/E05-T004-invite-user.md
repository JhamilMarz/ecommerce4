---
id: E05-T004
title: Invite a user (golden slice of Identity)
epic: E05
model: opus
commit: feat(identity)
depends_on: [E05-T003]
---
## Goal
Let a tenant user with permission invite another person to their own tenant: the user is created in Keycloak, joins the organization and gets an email to set a credential. Golden slice of the module; the later tasks copy it. Use the skill `new-slice`.
## Context (read only these)
- docs/adr/0015-user-management.md
- docs/errors.md
- docs/conventions.md (CQRS and results, Logging, Testing)
- src/BuildingBlocks/Platform.Keycloak/CLAUDE.md
- src/Modules/Identity/Platform.Modules.Identity/**
- src/Modules/Tenants/Platform.Modules.Tenants/Features/CreateTenant/**
- src/Modules/Tenants/Platform.Modules.Tenants/Features/TenantSettingsRules.cs
- tests/Platform.Modules.Tenants.Tests/Features/CreateTenant/**
- tests/Platform.Host.Tests/Tenants/CreateTenantEndpointTests.cs
- tests/Platform.Host.Tests/PlatformApi.cs
- tests/Platform.Host.Tests/FakeKeycloak.cs
- tests/Platform.Host.Tests/HostFactory.cs
## Allowed paths
- src/Modules/Identity/**
- tests/Platform.Modules.Identity.Tests/**
- tests/Platform.Host.Tests/**
- src/Host/Platform.Host/**
- README.md
## Notes
- `POST /api/identity/users`, permission `identity.users.invite`. Body: `email`, `firstName`, `lastName`, `locale`, `timeZone`. The tenant comes only from `ICurrentUser`.
- Calls, checked on Keycloak 26.8.2: `POST users` (201, id at the end of `Location`; 409 when the email exists) with `username` = email, `emailVerified: false` and required actions `UPDATE_PASSWORD`, `VERIFY_EMAIL`; `POST organizations/{tenant}/members` with the id as a JSON string (201; 409 when already a member); `PUT users/{id}/execute-actions-email?client_id=&redirect_uri=&lifespan=`.
- Keycloak lets a user join two organizations, the platform does not (docs/vision.md). On 409, adopt the user only if it has exactly this email, no organization (`GET organizations/members/{id}/organizations`) and is still pending: it is the rest of a failed invitation. Otherwise the email is taken.
- Endpoint tests in `tests/Platform.Host.Tests/Identity/InviteUserEndpointTests.cs`; later tasks copy them.
- Options `Platform:Identity`: `InvitationClientId`, `InvitationRedirectUri`, `InvitationLifetime` (24 h), checked at startup.
## Acceptance criteria
- [ ] Valid body: 201 with `Location` and `{ id, invitationSent }`; the user is a pending member of the tenant of the caller
- [ ] Email of any existing user, also one of another tenant: 409 `IDENTITY.EMAIL_TAKEN`, and that user does not change
- [ ] Joining the organization fails: 500; the same request later gives 201 with the same user
- [ ] The email fails: 201 with `invitationSent: false` and one `Warning` with the user id
- [ ] Invalid body: 400 `GENERAL.VALIDATION` with a table-driven test for every field; names with control characters or `<`, `>`, `&` are rejected
- [ ] Anonymous 401; without the permission 403; platform admin 403
- [ ] Logs have ids only; a test checks that email and names are absent
- [ ] Module `CLAUDE.md`: golden slice, error codes and permissions, within 40 lines
## Verification
dotnet test tests/Platform.Modules.Identity.Tests && dotnet test tests/Platform.Host.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Sending the invitation again (E05-T008)
- First user of a tenant (E05-T009)
- Roles of the user (E06)
