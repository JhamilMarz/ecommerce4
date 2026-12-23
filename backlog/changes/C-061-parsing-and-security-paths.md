---
id: C-061
title: Fix small parsing gaps and widen the security review
epic: changes
model: sonnet
commit: fix(orchestrator)
depends_on: [C-060]
---
## Goal
(1) `_inbox_entries` uses `splitlines`, which splits at U+2028 inside a JSON string. (2) `_blockers` strips only one `:N`, so `file.py:10-20` or `:10:5` counts as outside `Allowed paths`. (3) `_context_problems` keeps a backtick in "`src/M/**`." and skips the size limit. (4) `Platform.Web` (errors, logs) and `Platform.Persistence` (tenant data access) get no security review.
## Context (read only these)
- docs/agent-workflow.md (Security review, Task file)
- orchestrator/run.py
- orchestrator/backlog.py
## Allowed paths
- orchestrator/run.py
- orchestrator/backlog.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Acceptance criteria
- [ ] The inbox is split at newline only
- [ ] Line ranges and columns are stripped from a blocker path
- [ ] A backticked pattern followed by punctuation is limited
- [ ] `SECURITY_PATHS` has `Platform.Web` and `Platform.Persistence`, and the doc says so
- [ ] Docstrings that name only "the gate or the reviewer" also name the security reviewer
- [ ] One test per behavior
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_*.py"
## Out of scope
- Security review for changes of tests only
