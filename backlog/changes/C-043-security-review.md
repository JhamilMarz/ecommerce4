---
id: C-043
title: Review security-sensitive tasks with a second agent
epic: changes
model: opus
commit: feat(orchestrator)
effort: high
depends_on: [C-042]
---
## Goal
ADR-0014 asks for a security review by a second agent, only for tasks that touch authentication, permissions, tenants or personal data. E05 is the first epic that handles users, so it must exist before.
## Context (read only these)
- docs/adr/0012-context-engineering.md
- docs/adr/0014-verifiable-security.md
- docs/agent-workflow.md
- .claude/agents/reviewer.md
- orchestrator/agents.py
- orchestrator/run.py (complete, _metered, _review_prompt)
- orchestrator/efficiency.py
- orchestrator/tests/test_agents.py
- orchestrator/tests/test_run.py (tests of the review)
## Allowed paths
- .claude/agents/security-reviewer.md
- orchestrator/agents.py
- orchestrator/run.py
- orchestrator/efficiency.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Notes
- The changed files decide, not the author of the task: a list of path patterns (`Platform.Auth`, `Platform.Keycloak`, `Platform.MultiTenancy`, every module under `src/Modules`, `src/Host`, `deploy/`) in one constant.
- It runs after the normal reviewer approves, with the same tools, limits and answer format. A rejection counts as a retry like any other.
- The prompt looks for: missing or wrong access checks, access to data of another tenant, personal data or credentials in logs and errors, injection, unsafe defaults and tests that do not prove the denial. It names the ASVS id when one applies.
## Acceptance criteria
- [ ] A task that changes a listed path is committed only after both reviews approve; any other task has one review
- [ ] After a rejection by the security reviewer, the next attempt runs both reviews
- [ ] Its notes go to the inbox and its runs to the metrics with their own role; `efficiency.py` counts its first run as normal cost and later ones as rework
- [ ] A missing rules file stops the run with a clear message before the implementer starts, not after
- [ ] docs/agent-workflow.md describes the step, the role and the limits
## Verification
python3 -m unittest discover -s orchestrator/tests
## Out of scope
- Reviewing tasks that are already done
- Automatic scans of the running application (E11)
