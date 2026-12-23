---
id: C-045
title: Harden access token validation
epic: changes
model: sonnet
commit: fix(auth)
depends_on: [E05-T011]
---
## Goal
The API accepts only what it must, and tests prove it against the production validation parameters (ASVS V9, V6.8.2). Today `TrustFakeJwtIssuer` replaces `TokenValidationParameters` completely, so the 401 tests test the test setup.
## Context (read only these)
- src/BuildingBlocks/Platform.Auth/CLAUDE.md
- src/BuildingBlocks/Platform.Auth/JwtBearerOptionsSetup.cs
- src/BuildingBlocks/Platform.Testing/FakeJwtIssuer.cs
- tests/Platform.Auth.Tests/AuthenticationTests.cs
- docs/security/asvs/V09.md
## Allowed paths
- src/BuildingBlocks/Platform.Auth/**
- src/BuildingBlocks/Platform.Testing/FakeJwtIssuer.cs
- src/BuildingBlocks/Platform.Testing/CLAUDE.md
- tests/Platform.Auth.Tests/**
- tests/Platform.Testing.Tests/FakeJwtIssuerTests.cs
- tests/Platform.Host.Tests/**
- docs/security/asvs/**
## Acceptance criteria
- [ ] `ValidAlgorithms` is RS256 only; a token that is not an access token (ID token) is rejected with 401
- [ ] `TrustFakeJwtIssuer` changes only key, issuer, audience and metadata of the existing parameters
- [ ] Tests: unsigned, forged, wrong-algorithm, ID token, and `jku`/`x5u`/`jwk` headers → 401 `GENERAL.UNAUTHORIZED`
- [ ] Test: signing keys cannot be fetched → the request is rejected, never accepted
- [ ] ASVS rows V9.1.1, V9.1.2, V9.1.3, V9.2.2, V6.8.2 have their real state and proof
## Verification
dotnet test tests/Platform.Auth.Tests
## Out of scope
- Realm settings (signing keys, lifetimes)
- Logging of rejected tokens (C-046)
