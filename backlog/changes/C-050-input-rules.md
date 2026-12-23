---
id: C-050
title: Restrict unsafe characters in names and share locale rules
epic: changes
model: sonnet
commit: fix(shared)
depends_on: [E05-T011]
---
## Goal
Tenant names accept `<`, `>` and `&` and go to Keycloak as the organization description (ASVS V1.3.3). User names accept bidirectional overrides and zero-width spaces, which can disguise a name. Apply the restrictions, and move the IANA time zone and supported locale rules, duplicated in Identity and Tenants, to `Platform.SharedKernel`.
## Context (read only these)
- src/Modules/Tenants/Platform.Modules.Tenants/CLAUDE.md
- src/Modules/Tenants/Platform.Modules.Tenants/Domain/Tenant.cs
- src/Modules/Identity/Platform.Modules.Identity/Features/UserRules.cs
- src/BuildingBlocks/Platform.SharedKernel/CLAUDE.md
- docs/security/asvs/V01.md
## Allowed paths
- src/Modules/Tenants/**
- src/Modules/Identity/**
- src/BuildingBlocks/Platform.SharedKernel/**
- tests/Platform.Modules.Tenants.Tests/**
- tests/Platform.Modules.Identity.Tests/**
- tests/Platform.SharedKernel.Tests/**
- tests/Platform.Host.Tests/**
- docs/security/asvs/V01.md
## Acceptance criteria
- [ ] Tenant name with `<`, `>` or `&` → `VALIDATION.INVALID_FORMAT`, also in the domain
- [ ] User name with U+202A–U+202E, U+2066–U+2069 or U+200B → `VALIDATION.INVALID_FORMAT`; U+200C and U+200D stay valid
- [ ] One implementation of the time zone and locale rules; existing tests pass unchanged
- [ ] ASVS V1.3.3 has its real state
## Verification
dotnet test tests/Platform.Host.Tests
## Out of scope
- Currency rules (E07)
