---
id: E05-T010
title: End-to-end test of the user lifecycle
epic: E05
model: sonnet
commit: test(identity)
depends_on: [E05-T009]
---
## Goal
Prove with a real Keycloak, PostgreSQL and mailbox that an invited person gets the email, sets a credential and receives a valid tenant token, and that disabling takes access away.
## Context (read only these)
- docs/adr/0015-user-management.md
- src/Modules/Identity/Platform.Modules.Identity/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- tests/Platform.Host.Tests/EndToEnd/**
- tests/Platform.Host.Tests/HostFactory.cs
- tests/Platform.Host.Tests/PlatformApi.cs
## Allowed paths
- tests/Platform.Host.Tests/**
## Notes
- No permission source exists until E06: register a fake `IPermissionSource` in the host of the test. The claim `roles` has no mapper either, so a tenant user cannot pass `RequirePermission` with a real token: invite through the platform admin route and call the handlers of the other features for the rest.
- Following the email link means submitting the HTML forms of Keycloak. If that is fragile, set the credential with the bootstrap admin and check only that the link opens.
## Acceptance criteria
- [ ] `superadmin` creates a tenant and invites its first user: 201, `invitationSent: true`, one email in the mailbox with a link to Keycloak
- [ ] After the credential is set, `ICurrentUser` has the tenant, the locale and the time zone of the invitation
- [ ] Disable: refresh and login fail. Enable: login works and the old refresh token still fails
- [ ] An update keeps the attribute `roles`
- [ ] The tests have `Category=E2E`; the gate still starts no Keycloak
## Verification
dotnet test Platform.slnx --filter "Category=E2E"
## Out of scope
- Changes in the code of the module: a defect goes to `followups`
- Tests with real roles (E06)
