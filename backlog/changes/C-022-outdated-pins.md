---
id: C-022
title: Update outdated package pins
epic: changes
model: haiku
commit: chore(deps)
depends_on: [E04-T013]
---
## Goal
Update the pins left behind by C-012: `Npgsql` 10.0.3 → 10.0.4, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.1 → 10.0.4, `Microsoft.CodeAnalysis.BannedApiAnalyzers` 5.0.0 → 5.6.0. Also check whether the `Microsoft.Bcl.Cryptography` pin (GHSA-jhxf-6qff-p2jg) is still needed.
## Context (read only these)
- Directory.Packages.props
## Allowed paths
- Directory.Packages.props
## Acceptance criteria
- [ ] The three packages are at the listed versions or a later patch of the same minor
- [ ] The `Microsoft.Bcl.Cryptography` pin is removed only if the build has no vulnerability warning without it; the result says which
- [ ] The gate passes
## Verification
python3 orchestrator/gate.py
## Out of scope
- Major updates (`Microsoft.Extensions.TimeProvider.Testing` 11)
