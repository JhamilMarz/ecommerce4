---
id: C-065
title: Harden the packages gate step
epic: changes
model: sonnet
commit: fix(orchestrator)
depends_on: [E05-T011]
---
## Goal
(1) Text printed by dotnet after the JSON makes the vulnerability answer "unreadable": findings are dropped, and a local run passes. (2) The parser is tested only with hand-written answers. (3) `license_allowlist.txt` accepts a package for every version.
## Context (read only these)
- orchestrator/packages_check.py
- orchestrator/license_allowlist.txt
- orchestrator/tests/test_packages_check.py
- docs/agent-workflow.md (Operational concerns)
## Allowed paths
- orchestrator/packages_check.py
- orchestrator/license_allowlist.txt
- orchestrator/tests/**
- docs/agent-workflow.md
## Acceptance criteria
- [ ] Text after the JSON does not hide findings
- [ ] A test uses a real `dotnet list package --vulnerable --format json` answer (no local paths in the fixture)
- [ ] An allowlist line is `package version reason`; another version fails
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_packages_check.py"
## Out of scope
- Outdated packages and container images (E11)
