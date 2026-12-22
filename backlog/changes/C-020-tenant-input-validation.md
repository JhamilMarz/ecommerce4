---
id: C-020
title: Reject null characters in tenant names and pseudo time zones
epic: changes
model: sonnet
commit: fix(tenants)
depends_on: [E04-T013]
---
## Goal
`CreateTenant` accepts a name with U+0000, which PostgreSQL cannot store: the request ends in 500 after the Keycloak organization was created. `Tenant.IsValidTimeZone` can accept pseudo zones of the server zoneinfo (`localtime`, `posixrules`, `posix/...`, `right/...`) that are not IANA ids. `CreateTenant` is the golden slice, so later features copy the check.
## Context (read only these)
- src/Modules/Tenants/Platform.Modules.Tenants/CLAUDE.md
- src/Modules/Tenants/Platform.Modules.Tenants/Features/CreateTenant/CreateTenant.cs
- src/Modules/Tenants/Platform.Modules.Tenants/Features/ListTenants/ListTenants.cs (search rule)
- src/Modules/Tenants/Platform.Modules.Tenants/Domain/Tenant.cs
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
- tests/Platform.Host.Tests/**
## Acceptance criteria
- [ ] POST /api/tenants with a control character in `name` → 400 with `VALIDATION.INVALID_FORMAT` on `name`, and no call to Keycloak
- [ ] `localtime`, `posixrules` and ids starting with `posix/` or `right/` are invalid time zones on any machine
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests
## Out of scope
- Currency catalog (E07)
