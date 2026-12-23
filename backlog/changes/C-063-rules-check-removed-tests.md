---
id: C-063
title: Fail a rules task that removes architecture tests
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [E05-T011]
---
## Goal
The rules check runs the old tests against the new rules, but nothing deterministic stops a rules task from deleting a test or fixture in its commit, which shrinks what the next check compares with. Only the reviewer prompt forbids it.
## Context (read only these)
- docs/agent-workflow.md (Rules task)
- orchestrator/rules_check.py
- orchestrator/tests/test_rules_check.py
## Allowed paths
- orchestrator/rules_check.py
- orchestrator/tests/test_rules_check.py
- docs/agent-workflow.md
## Acceptance criteria
- [ ] Every test name that passed at `HEAD` also exists and passes with the tests of the task; else the check fails and names it
- [ ] A removed fixture file of `HEAD` fails the check
- [ ] Tests for both
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_rules_check.py"
## Out of scope
- Detecting a weakened test body (reviewer)
