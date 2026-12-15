---
id: E01-T007
title: Gate script
epic: E01
model: sonnet
commit: build(gate)
depends_on: [E01-T004, E01-T006]
---
## Goal
One command answers "is this commit acceptable?" for the owner, CI and the orchestrator, with output short enough to feed back to an agent.
## Context (read only these)
- docs/agent-workflow.md (Orchestrator)
- docs/conventions.md (Testing, Definition of Done)
- orchestrator/coverage_check.py
## Allowed paths
- orchestrator/gate.py
- orchestrator/tests/test_gate.py
## Acceptance criteria
- [ ] Steps in order, stopping at the first failure: build, format check, tests with coverage, coverage thresholds, orchestrator unit tests
- [ ] Architecture tests run as part of the solution tests, not twice
- [ ] Tests exclude `Category=E2E`; old coverage results are removed before each run
- [ ] On success prints one line per step; on failure prints the step name and only relevant lines (compiler errors, failed tests with message, coverage report), without duplicates, at most 60 lines
- [ ] Exit code 0 only if every step passes; also usable as a function returning step and trimmed output
- [ ] Unit tests cover the trimming of build, format and test output samples, and the stop at first failure, with a fake command runner
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/gate.py
## Out of scope
- Retries and agents (E01-T010)
