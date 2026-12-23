---
id: C-066
title: Make the ASVS table check hold in CI
epic: changes
model: sonnet
commit: fix(orchestrator)
depends_on: [E05-T011]
---
## Goal
The check compares with `HEAD`, so in CI a removed or edited requirement row passes once committed. A proof naming a gitignored file passes locally but is missing in a clean checkout.
## Context (read only these)
- orchestrator/asvs.py
- orchestrator/tests/test_asvs.py
- .github/workflows/ci.yml
- docs/agent-workflow.md (Operational concerns)
## Allowed paths
- orchestrator/asvs.py
- orchestrator/tests/test_asvs.py
- .github/workflows/ci.yml
- docs/agent-workflow.md
## Acceptance criteria
- [ ] In CI a row removed or changed by any commit of the push or pull request fails
- [ ] A proof must be a tracked file, or a new file that is not ignored
- [ ] Tests for both
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_asvs.py"
## Out of scope
- Changing requirement rows
