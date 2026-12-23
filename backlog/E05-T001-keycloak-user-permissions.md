---
id: E05-T001
title: Least-privilege user management in the realm
epic: E05
model: opus
commit: feat(keycloak)
depends_on: [C-043]
---
## Goal
Let the service account `platform-provisioner` manage tenant users without being able to take over the platform, and declare the user attributes the platform needs (ADR-0015).
## Context (read only these)
- docs/adr/0015-user-management.md
- docs/adr/0002-authentication-authorization.md
- deploy/keycloak/platform-realm.json
- tests/Platform.Testing.Tests/KeycloakFixtureTests.cs
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
## Allowed paths
- deploy/keycloak/platform-realm.json
- tests/Platform.Testing.Tests/**
- src/BuildingBlocks/Platform.Testing/**
- README.md
## Notes
- Checked on Keycloak 26.8.2, realm import included: `adminPermissionsEnabled: true` plus a client `admin-permissions` whose `authorizationSettings` have a client policy for the provisioner, the same policy with logic `NEGATIVE`, a scope permission `view`, `manage` on all `Users`, and a scope permission on the resource `<id of superadmin>` that applies the negative policy to every scope.
- `superadmin` needs a fixed `id` in the file, because the last permission names it. Do not give the role `manage-users` or `view-users`.
- Undeclared attributes are dropped without an error. Declare `zoneinfo` (user may edit) and `roles` (multivalued, only `admin` may view and edit) in the user profile, component `org.keycloak.userprofile.UserProfileProvider`; keep the default attributes. The import of this component was not tried.
- Brute force protection is off by default although ADR-0002 counts on it: set `bruteForceProtected`.
## Acceptance criteria
- [ ] E2E test with the provisioner token: create, read, update, disable, log out and delete a user, and add it to an organization, all succeed
- [ ] E2E test with the same token: reset the credential of `superadmin`, edit `superadmin`, and assign the realm role `platform-admin` to a user all give 403
- [ ] E2E test: `locale`, `zoneinfo` and `roles` of a created user are read back; the user cannot change `roles` through the account API
- [ ] E2E test: repeated failed logins lock the user temporarily
- [ ] The E2E tests of E04 still pass; README says how to import the changed realm in an existing dev stack
## Verification
dotnet test Platform.slnx --filter "Category=E2E"
## Out of scope
- Mapper of the claim `roles` (E06)
- Email (E05-T002)
- Production realm (E11)
