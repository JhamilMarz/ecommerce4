---
id: C-053
title: Guard superadmin and bind Keycloak fixture ports to localhost
epic: changes
model: sonnet
commit: test(testing)
depends_on: [E05-T011]
---
## Goal
The exclusion of `superadmin` from the provisioner is tested for read, edit, credential reset and impersonation only. The fixture publishes Keycloak and the unauthenticated Mailpit API on all interfaces, so the local network can read action links of a test run.
## Context (read only these)
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- src/BuildingBlocks/Platform.Testing/KeycloakFixture.cs
- src/BuildingBlocks/Platform.Testing/KeycloakFixture.Mailpit.cs
- tests/Platform.Testing.Tests/KeycloakUserManagementTests.cs
- docs/adr/0015-user-management.md
## Allowed paths
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
## Acceptance criteria
- [ ] E2E: the provisioner cannot delete, log out or add `superadmin` to an organization; a failure of the delete case cannot break other tests of the container
- [ ] A test on the realm file fails when a user or service account with a realm or `realm-management` role is not excluded as `superadmin` is (the provisioner itself is listed with a reason)
- [ ] Keycloak and Mailpit ports of the fixture are bound to 127.0.0.1
- [ ] The XML doc of `KeycloakFixture` matches its `CLAUDE.md` (about 30 s; `IClassFixture` or `ICollectionFixture`)
## Verification
dotnet test tests/Platform.Testing.Tests
## Out of scope
- Changes to the realm file; if the provisioner can add `superadmin`, report it as a `blocker`
