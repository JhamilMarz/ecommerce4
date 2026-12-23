---
id: C-062
title: Fail on project files that turn checks off
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-061]
---
## Goal
A `.csproj` can set `NoWarn`, `TreatWarningsAsErrors` false, `NuGetAuditSuppress` or `AllowUnsafeBlocks`, and only the reviewer would notice; an automatic blocker fix may change a `.csproj` or a `nuget.config`. Check it deterministically for every task.
## Context (read only these)
- docs/agent-workflow.md (Blocker fix, Operational concerns)
- orchestrator/checks.py
- orchestrator/blocker.py
## Allowed paths
- orchestrator/checks.py
- orchestrator/blocker.py
- orchestrator/project_allowlist.txt
- orchestrator/tests/**
- docs/agent-workflow.md
## Acceptance criteria
- [ ] The gate step `context` fails on each of the four settings in any `.csproj`; an existing use that is needed is listed with a reason
- [ ] `blocker.refusal` refuses `nuget.config` in any letter case
- [ ] Tests for both
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_*.py"
## Out of scope
- Automatic fixes of `Directory.Packages.props`
