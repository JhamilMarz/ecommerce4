---
id: C-052
title: Cover user reads and adoption on real Keycloak
epic: changes
model: sonnet
commit: test(identity)
depends_on: [C-051]
---
## Goal
No end-to-end test shows that the list and single reads of Keycloak organization members return `attributes` and `requiredActions`; if not, `locale`, `timeZone` and `pending` are silently wrong. Adoption of a failed invitation and refusal of a user of another tenant ran only against fakes.
## Context (read only these)
- src/Modules/Identity/Platform.Modules.Identity/CLAUDE.md
- src/Modules/Identity/Platform.Modules.Identity/Users/KeycloakTenantUsers.cs
- tests/Platform.Host.Tests/EndToEnd/RealPlatform.cs
- tests/Platform.Host.Tests/EndToEnd/UserLifecycleTests.cs
## Allowed paths
- tests/Platform.Host.Tests/EndToEnd/**
- src/Modules/Identity/**
- tests/Platform.Modules.Identity.Tests/**
## Acceptance criteria
- [ ] E2E: a pending user with locale and time zone has them and `pending` in `GET /api/identity/users` and `/{id}`; if Keycloak omits them, the client is fixed
- [ ] E2E: a pending user without organization is adopted by a new invitation; a user of another tenant → 409 `IDENTITY.EMAIL_TAKEN`
- [ ] The comment in `RealPlatform.CreateMemberAsync` no longer says that the service account has no access to users (ADR-0015)
## Verification
dotnet test tests/Platform.Host.Tests --filter "Category=E2E"
## Out of scope
- Submitting the Keycloak forms of the invitation link
