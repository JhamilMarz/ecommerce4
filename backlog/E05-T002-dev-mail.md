---
id: E05-T002
title: Send Keycloak emails to a local mailbox
epic: E05
model: sonnet
commit: feat(deploy)
depends_on: [E05-T001]
---
## Goal
Invitations are emails sent by Keycloak (ADR-0015). Development and end-to-end tests need an SMTP server that delivers nothing outside: Mailpit.
## Context (read only these)
- docs/adr/0015-user-management.md
- deploy/docker-compose.yml
- deploy/.env.example
- deploy/keycloak/platform-realm.json
- src/BuildingBlocks/Platform.Testing/KeycloakFixture.cs
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- tests/Platform.Testing.Tests/KeycloakFixtureTests.cs
- tests/Platform.Testing.Tests/RepositoryTests.cs
- README.md (Getting started)
## Allowed paths
- deploy/docker-compose.yml
- deploy/.env.example
- deploy/keycloak/platform-realm.json
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
- README.md
## Notes
- Image `axllent/mailpit`, pinned to a version: SMTP on 1025, web and API on 8025 (`GET /api/v1/messages`), published only on 127.0.0.1, with a memory limit. Development only (golden rule 9).
- `smtpServer` of the realm takes host, port and sender from environment variables, as the client credential already does, so that E11 can set real values.
- The fixture starts Mailpit in the same Docker network as Keycloak and gives access to the received messages.
## Acceptance criteria
- [ ] `docker compose up` starts Mailpit; README names its address
- [ ] E2E test: an actions email requested with the provisioner token arrives, in Spanish for a user with locale `es`
- [ ] A test checks that the image of the fixture and the one of compose match, as for Keycloak
- [ ] Tests that do not use Keycloak do not start Mailpit
## Verification
dotnet test tests/Platform.Testing.Tests
## Out of scope
- Real SMTP server and sender domain (E11)
- Email templates with own branding
