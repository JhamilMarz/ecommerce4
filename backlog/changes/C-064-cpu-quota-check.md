---
id: C-064
title: Check that the CPU quota is in effect
epic: changes
model: sonnet
commit: fix(orchestrator)
depends_on: [E05-T011]
---
## Goal
If the cpu cgroup controller is not delegated to the systemd user manager, `CPUQuota` is ignored without an error while the run reports "(systemd scope)". The probe checks only the exit code of `systemd-run`.
## Context (read only these)
- orchestrator/cpu_limit.py
- orchestrator/tests/test_cpu_limit.py
- docs/agent-workflow.md (Operational concerns)
## Allowed paths
- orchestrator/cpu_limit.py
- orchestrator/tests/test_cpu_limit.py
- docs/agent-workflow.md
## Acceptance criteria
- [ ] The limit is reported as a systemd scope only when the cgroup of the scope has the quota (`cpu.max`); else affinity is used and the first line says so
- [ ] Tests for both cases
## Verification
python3 -m unittest discover -s orchestrator/tests -p "test_cpu_limit.py"
## Out of scope
- Limiting containers
