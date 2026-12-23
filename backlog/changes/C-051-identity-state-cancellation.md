---
id: C-051
title: Finish disable and enable after an aborted request
epic: changes
model: sonnet
commit: fix(identity)
depends_on: [C-050]
---
## Goal
`DisableUser` and `EnableUser` pass the request token to the Keycloak write. If the request is aborted after Keycloak applied it, sessions are not ended and the "disabled"/"enabled" event is never logged, also not on a repeat. Ignore cancellation from the first write on, as `AddAsync` does after the join.
## Context (read only these)
- src/Modules/Identity/Platform.Modules.Identity/CLAUDE.md
- src/Modules/Identity/Platform.Modules.Identity/Features/DisableUser/DisableUser.cs
- src/Modules/Identity/Platform.Modules.Identity/Features/EnableUser/EnableUser.cs
- src/Modules/Identity/Platform.Modules.Identity/Users/ITenantUsers.cs
## Allowed paths
- src/Modules/Identity/**
- tests/Platform.Modules.Identity.Tests/**
## Acceptance criteria
- [ ] From the first Keycloak write on, both handlers use `CancellationToken.None`; handler tests prove it with a cancelled request token
- [ ] `ITenantUsers` docs: `AddAsync` completes a user on the next call only when the failure came before the join; the `FindAsync` summary has a space after "tenant:"
## Verification
dotnet test tests/Platform.Modules.Identity.Tests
## Out of scope
- Rejecting writes of a disabled caller (E06)
