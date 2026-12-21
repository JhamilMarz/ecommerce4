---
id: C-005
title: Context size and secret checks in the gate
epic: changes
model: sonnet
commit: build(gate)
depends_on: [C-003]
---
## Goal
Move checks that agents now do by reading files into the gate, where they cost no tokens. The context levels of ADR-0012 have size limits that only closure tasks verify, and golden rule 8 (no secrets in code) has no check at all. Add a gate step that enforces both on every task.
## Context (read only these)
- docs/agent-workflow.md (Context levels, Task file, Operational concerns)
- orchestrator/gate.py
- orchestrator/tests/test_gate.py
## Allowed paths
- orchestrator/gate.py
- orchestrator/checks.py
- orchestrator/secret_allowlist.txt
- orchestrator/tests/**
- docs/agent-workflow.md
## Acceptance criteria
- [ ] New step `context` in the gate, before `build`, implemented in `orchestrator/checks.py` with the Python standard library only
- [ ] It fails, naming file and line count, when root `CLAUDE.md` has more than 80 lines, any other `CLAUDE.md` under `src/` or `samples/` more than 40, or a task file of a `todo` task in `backlog/index.json` more than 60
- [ ] It fails when a file tracked by git or new in the working tree contains a likely secret: a private key header, an AWS access key id, a JWT-shaped token, or a connection string or assignment with a literal `Password=` / `password:` / `secret` value that is not empty and not a `${...}` placeholder. Binary files, `.git/` and ignored files are skipped
- [ ] `orchestrator/secret_allowlist.txt` lists accepted findings as `path` plus a reason; the step ignores only those
- [ ] The gate passes on the current repository; each finding allowed to make it pass is listed in the allowlist and in the result
- [ ] The rows context size checks and secret scan of "Operational concerns" say how they are handled now
- [ ] Unit tests cover each size limit, each secret pattern, placeholders, the allowlist and skipped files
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/gate.py
## Out of scope
- Removing a real secret from the history: report it in the result and the followups
- Third-party scanners
