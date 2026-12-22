---
id: C-024
title: Gate check for unclosed code fences in context files
epic: changes
model: haiku
commit: feat(orchestrator)
depends_on: [E04-T013]
---
## Goal
An unclosed code fence in a building block `CLAUDE.md` (closing fence joined to the last code line) was found only at review and cost a retry. The `context` step of the gate must report it.
## Context (read only these)
- orchestrator/checks.py (check_context)
- orchestrator/tests/test_checks.py
## Allowed paths
- orchestrator/checks.py
- orchestrator/tests/test_checks.py
## Acceptance criteria
- [ ] `check_context` fails, naming the file, when a `CLAUDE.md` it already checks has an odd number of lines that start (after spaces) with three backticks
- [ ] Tests cover a balanced file, an unclosed one and a closing fence joined to a code line
## Verification
python3 -m unittest discover -s orchestrator/tests
## Out of scope
- Other Markdown checks
