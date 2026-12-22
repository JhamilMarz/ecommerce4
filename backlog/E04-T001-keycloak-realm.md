---
id: E04-T001
title: Keycloak realm for development and tests
epic: E04
model: sonnet
commit: feat(deploy)
depends_on: []
---
## Goal
Create the realm `platform` from a file that Keycloak imports at startup, so that a developer gets real access tokens that `Platform.Auth` accepts, and add a Keycloak fixture to `Platform.Testing` that starts the same realm for end-to-end tests.
## Context (read only these)
- docs/adr/0002-authentication-authorization.md
- docs/adr/0003-multitenancy.md (Decision)
- docs/conventions.md (Testing, Git)
- deploy/docker-compose.yml
- deploy/.env.example
- README.md (Getting started)
- src/Host/Platform.Host/appsettings.Development.json
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
## Allowed paths
- deploy/**
- README.md
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
## Notes
- Checked on the pinned image 26.8.2: `start-dev --import-realm` reads `/opt/keycloak/data/import`, skips an existing realm and replaces `${NAME}` with environment variables.
- A `clientScopes` list in the file replaces the built-in scopes: without `basic` and `roles` the tokens lose `sub` and `realm_access`. The built-in `organization` mapper sends only the key; ADR-0003 needs `addOrganizationId: true`. That mapper works only inside a scope named `organization`, and a second mapper for the claim makes an invalid array. So the file lists every scope it uses, with the one mapper changed.
- Clients: `platform-spa` (public, code + PKCE), `platform-dev` (public, password grant, for local use and tests only), `platform-provisioner` (confidential, service account). The first two have default scope `organization` and audience `platform-api`.
- The service account needs the scope `kc-admin-api` (without it the Admin API answers 401) and only the role `manage-organizations` of `realm-management`.
- Credentials come only from variables: `KEYCLOAK_PROVISIONER_SECRET`, `KEYCLOAK_SUPERADMIN_PASSWORD`. Do not read or edit `deploy/.env`; README tells the owner to add them.
- The fixture uses the generic container builder of the Testcontainers package already referenced, generated credentials and a 768 MB limit.
## Acceptance criteria
- [ ] Compose imports the realm: organizations enabled, access token 300 s, languages `en` and `es`, realm role `platform-admin`, and a user `superadmin` with that role
- [ ] `KeycloakFixture` starts the image of the compose file with the realm file of `deploy/`; a test keeps both image names equal, as for PostgreSQL
- [ ] E2E test: the token of `superadmin` has audience `platform-api`, a Guid `sub`, `platform-admin` in `realm_access.roles` and no `organization`
- [ ] E2E test: `platform-provisioner` creates an organization (201) and gets 403 on `GET /admin/realms/platform/users`
- [ ] E2E test: the token of a member has exactly `{"<key>": {"id": "<organization id>"}}` in `organization`
- [ ] Tests that start Keycloak have `Category=E2E`, so the gate skips them
- [ ] README: new variables, how to get a token with `platform-dev`, and no more text saying that the realm does not exist. `Platform.Testing/CLAUDE.md` documents the fixture within 40 lines
## Verification
dotnet test tests/Platform.Testing.Tests
## Out of scope
- Production realm and hostname (E11)
- Mapper of the `roles` claim (E06)
- Users through the platform (E05)
