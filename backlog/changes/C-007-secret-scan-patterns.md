---
id: C-007
title: Secret scan patterns and missing tests
epic: changes
model: sonnet
commit: fix(gate)
depends_on: [C-006]
---
## Goal
Reviewers found gaps in `orchestrator/checks.py` during C-005. Names that only end in the word password, such as a database password variable, are not caught because the underscore counts as a word character. A connection string with an empty password followed by another option is a false positive, because the space after the equals sign lets the next option count as the value. Two test gaps remain. Fix both patterns and close the gaps.
## Context (read only these)
- orchestrator/checks.py
- orchestrator/tests/test_checks.py
- orchestrator/secret_allowlist.txt
## Allowed paths
- orchestrator/checks.py
- orchestrator/tests/test_checks.py
- orchestrator/secret_allowlist.txt
## Acceptance criteria
- [ ] A name ending in password with a literal value (`.env` style and `name: value` style) is flagged; placeholders and empty values are not
- [ ] An empty password field followed by another connection string option is not flagged
- [ ] The placeholder test case with a space before the colon tests what its name says: it reaches the placeholder check
- [ ] A test shows that git-ignored files are skipped, and one runs the `git ls-files` path in a temporary git repository
- [ ] Files that now fail only because of prose are listed in the allowlist with a reason, or reworded; the gate passes
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/gate.py
## Out of scope
- The inbox file (C-006)
- Per-line allowlisting
