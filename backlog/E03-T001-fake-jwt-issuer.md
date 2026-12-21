---
id: E03-T001
title: Fake JWT issuer
epic: E03
model: sonnet
commit: test(testing)
depends_on: [C-002, C-004, C-005]
---
## Goal
Add a fake JWT issuer to `Platform.Testing`, so that the authentication and authorization tests of E03 and later epics create signed tokens with any claims, without Keycloak and without network calls.
## Context (read only these)
- docs/adr/0002-authentication-authorization.md
- docs/adr/0003-multitenancy.md (Decision)
- docs/architecture.md (Request flow and authorization)
- docs/conventions.md (General, Testing)
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
- Directory.Packages.props
## Allowed paths
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
- Directory.Packages.props
## Notes
- Package `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.x (MIT, Microsoft): it brings the token handler and `JwtBearerOptions`. Reason: the platform validates Keycloak tokens with it (ADR-0002).
- `Platform.Testing` must not reference `Platform.Auth` (E03-T002): the tests of `Platform.Auth` use this issuer.
- Claim shapes follow docs/architecture.md: `sub` (Guid), `organization` as a JSON object `{"<tenant key>": {"id": "<tenant id>"}}`, `roles` as a JSON array of role ids, `locale`, `zoneinfo`; the platform admin has `realm_access.roles` containing `platform-admin` and no `organization`.
## Acceptance criteria
- [ ] The issuer signs RS256 tokens with an RSA key created in memory; issuer and audience are fixed public values
- [ ] Helpers create a tenant user token (user id, tenant key, tenant id, role ids, optional locale and zone) and a platform admin token; any extra claim can be added
- [ ] Helpers create invalid tokens for negative tests: expired, signed by another key, wrong issuer, wrong audience
- [ ] One method configures every `JwtBearerOptions` of a test host to trust the issuer: signing key, issuer, audience, no metadata download
- [ ] Test with a minimal app using `AddJwtBearer`: a valid token gives 200; each invalid token gives 401; the claims arrive with the shapes of the Notes
- [ ] No private key or token is written to logs or test output
## Verification
dotnet test tests/Platform.Testing.Tests
## Out of scope
- Token validation of the platform (E03-T002)
- Tests against a real Keycloak (`Category=E2E`, later epics)
