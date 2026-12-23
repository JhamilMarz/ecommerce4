---
id: C-049
title: Require https for the Keycloak base URL outside Development
epic: changes
model: sonnet
commit: fix(keycloak)
depends_on: [E05-T011]
---
## Goal
`Platform:Keycloak:BaseUrl` accepts http everywhere, so the client credential and admin tokens can travel unencrypted. Require https outside `Development`, as `PlatformAuthOptionsValidator` does for `Authority`.
## Context (read only these)
- src/BuildingBlocks/Platform.Keycloak/CLAUDE.md
- src/BuildingBlocks/Platform.Keycloak/PlatformKeycloakOptionsValidator.cs
- src/BuildingBlocks/Platform.Keycloak/PlatformKeycloakExtensions.cs
- src/BuildingBlocks/Platform.Auth/PlatformAuthOptionsValidator.cs
- docs/security/asvs/V12.md
## Allowed paths
- src/BuildingBlocks/Platform.Keycloak/**
- tests/Platform.Keycloak.Tests/**
- tests/Platform.Host.Tests/**
- README.md
- docs/security/asvs/V12.md
## Acceptance criteria
- [ ] Outside `Development` an http `BaseUrl` stops the startup with a message naming the key; in `Development` it is accepted
- [ ] README says it, and the ASVS V12 rows it changes have their real state
## Verification
dotnet test tests/Platform.Keycloak.Tests
## Out of scope
- TLS certificates and the production compose (E11), PostgreSQL TLS
