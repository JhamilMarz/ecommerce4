---
id: C-039
title: Validate the ASVS requirement table in the gate
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-038]
---
## Goal
The table in `docs/security/asvs/` says how each ASVS requirement is proven. A proof that names a deleted test is worse than none, so the gate checks the table.
## Context (read only these)
- docs/adr/0014-verifiable-security.md
- docs/security/asvs/README.md
- docs/security/asvs/V09.md
- orchestrator/checks.py
- orchestrator/gate.py (_check_context)
- orchestrator/tests/test_checks.py
## Allowed paths
- orchestrator/asvs.py
- orchestrator/gate.py
- orchestrator/tests/test_asvs.py
- orchestrator/tests/test_gate.py
- docs/agent-workflow.md
## Notes
- The check is part of the gate step `context`. `python3 orchestrator/asvs.py` prints the count of each state per chapter.
- The known ids are the ones of the table in `HEAD`, so a row cannot disappear.
## Acceptance criteria
- [ ] Fails on: a removed or repeated id, a changed requirement text, an unknown state, a row with the wrong number of columns
- [ ] `proven` and `decision` need at least one path that exists in the repository; `planned` needs an epic or task id that exists in docs/roadmap.md or `backlog/index.json`; `not-applicable` needs a reason
- [ ] Every message names file and requirement id
- [ ] The table of today passes, with all rows `open`
- [ ] docs/agent-workflow.md describes the check in the table of operational concerns
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/gate.py
## Out of scope
- Filling the table (C-040, C-041, C-042)
- Failing on `open` rows: version 1.0 (E11)
