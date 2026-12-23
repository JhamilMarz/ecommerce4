---
id: C-058
title: Align ADRs and the workflow doc with what exists
epic: changes
model: sonnet
commit: docs(adr)
depends_on: [E05-T011]
---
## Goal
ADR-0012, ADR-0014, ADR-0015 and the workflow doc are behind the code. Record what is built; decide nothing new.
## Context (read only these)
- docs/adr/0012-context-engineering.md
- docs/adr/0014-verifiable-security.md
- docs/adr/0015-user-management.md
- docs/agent-workflow.md (Orchestrator, Operational concerns)
## Allowed paths
- docs/adr/0012-context-engineering.md
- docs/adr/0014-verifiable-security.md
- docs/adr/0015-user-management.md
- docs/agent-workflow.md
## Acceptance criteria
- [ ] ADR-0012: architecture rule tasks are no longer "after E04"; the definition of rework also counts the first security reviewer run as normal cost
- [ ] ADR-0014: requirement table, analyzer rules, `packages` gate step, endpoint access check and security review are marked as existing
- [ ] ADR-0015: the exclusion of `superadmin` needs the positive and the negative client policy (UNANIMOUS), because the negative one alone lets every other client, such as `admin-cli`, reset its credential; the same applies to further platform administrators and to service accounts with admin roles
- [ ] ADR-0015: the platform admin invites the first user of a tenant (tenant from the route, checked against Keycloak)
- [ ] agent-workflow: the context check also fails on an unclosed code fence; the `blocked` paragraph names the security review
## Verification
python3 orchestrator/gate.py
## Out of scope
- Code, realm file
