---
id: C-006
title: Secret scan must not fail on the findings inbox
epic: changes
model: haiku
commit: fix(gate)
depends_on: [E03-T011]
---
## Goal
Agents write findings about the secret scan into `backlog/inbox.jsonl`, and the scan flags that prose. During E03 this failed the gate for every task until triage. The inbox holds only agent prose, so the scan must not read it. Make the gate pass with findings in the inbox, and keep scanning every other file.
## Context (read only these)
- orchestrator/checks.py
- orchestrator/secret_allowlist.txt
- orchestrator/tests/test_checks.py
## Allowed paths
- orchestrator/secret_allowlist.txt
- orchestrator/checks.py
- orchestrator/tests/test_checks.py
## Acceptance criteria
- [ ] A line of `backlog/inbox.jsonl` that looks like an assignment of a literal value to a password or secret name does not fail the `context` step
- [ ] The same line in any other file still fails
- [ ] The choice (allowlist entry with a reason, or skip in the scan) is stated in the result, with the reason
- [ ] A unit test covers both cases
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/gate.py
## Out of scope
- Changing the scan patterns (C-007)
