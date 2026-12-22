---
id: E04-T012
title: End-to-end test of the tenant lifecycle
epic: E04
model: sonnet
commit: test(tenants)
depends_on: [E04-T001, E04-T009]
---
## Goal
Prove with a real Keycloak and PostgreSQL that the platform admin creates a tenant, that the token of its member is a valid tenant token for the host, and that suspension takes access away. Unit tests use a stub of Keycloak and cannot show that the realm, the client and the claims fit together. CI runs these tests, because the gate skips them.
## Context (read only these)
- docs/adr/0003-multitenancy.md (Decision)
- docs/conventions.md (Testing)
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
- src/Modules/Tenants/Platform.Modules.Tenants/CLAUDE.md
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/**
- .github/workflows/ci.yml
- README.md
## Allowed paths
- tests/Platform.Host.Tests/**
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
- .github/workflows/ci.yml
- README.md
## Notes
- The host uses the real authority, not `TrustFakeJwtIssuer`. The authority is `http`, which `Platform.Auth` accepts only in `Development`.
- Create the member with the bootstrap admin of the fixture: the service account has no access to users.
- To see the tenant that the host reads from a token, use an endpoint that exists only in the test, not a new one in the host.
- CI: a second job in `ci.yml`, next to the gate, with a filter for `Category=E2E`.
## Acceptance criteria
- [ ] `superadmin` creates a tenant through `POST /api/tenants`: 201, and the organization has the id of the tenant
- [ ] With the token of a member, `ICurrentUser.Tenant` has the key and the id of that tenant
- [ ] After suspension the refresh of the member fails, and a new login gives a token without tenant; after activation a new login has the tenant again
- [ ] Creating a tenant whose organization already exists without a row gives 201 with the id of that organization
- [ ] All these tests have `Category=E2E`; the gate still passes without starting Keycloak
- [ ] The CI job runs every E2E test of the solution, and README has the command to run them locally
## Verification
dotnet test Platform.slnx --filter "Category=E2E"
## Out of scope
- Settings (E04-T010): no permission source until E06
- Changes in the code of the module: a defect goes to `followups`
