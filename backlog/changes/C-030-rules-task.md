---
id: C-030
title: Rules task for the architecture tests
epic: changes
model: opus
commit: feat(orchestrator)
depends_on: [C-029]
---
## Goal
No agent may change `tests/Platform.Architecture.Tests/`, so a new rule or a bug in one stops the flow. Add the rules task designed in `docs/agent-workflow.md`: a task type that changes only that folder, with a check that every violation detected before is still detected. All other tasks keep the ban, so no agent can relax a rule to pass its own code.
## Context (read only these)
- docs/agent-workflow.md (Rules for agents, Task file, Designs for after E04)
- docs/adr/0012-context-engineering.md (Principles, Where a person decides)
- orchestrator/backlog.py
- orchestrator/run.py (_path_violations, _check, complete)
- orchestrator/gate.py (run_command, trim_tests, GateResult)
- orchestrator/tests/test_backlog.py
- orchestrator/tests/test_run.py
- tests/Platform.Architecture.Tests/BoundaryRulesTests.cs
- tests/Platform.Architecture.Tests/Architectures.cs
## Allowed paths
- orchestrator/backlog.py
- orchestrator/run.py
- orchestrator/rules_check.py
- orchestrator/tests/**
- docs/agent-workflow.md
## Notes
- The check needs the rule files of the task together with the tests (`*Tests.cs`) and `Fixtures/` of `HEAD`. Build that in a temporary git worktree outside the repository, never in the working tree, and remove it also after a failure.
- If the old tests do not compile with the new rules, the check fails: that is the safe side.
## Acceptance criteria
- [ ] Front matter `rules: true`; the validator accepts only `true` or `false`
- [ ] The validator rejects a rules task that lists a path outside `tests/Platform.Architecture.Tests/`, and any other task that lists one inside it. The path check of a running task applies the same rule
- [ ] After the gate passes for a rules task, the tests and fixtures of `HEAD` run against its rules. A failure counts as a failed attempt, with step `rules check` and trimmed output
- [ ] When the folder does not exist in `HEAD`, the check passes and says that there was nothing to compare
- [ ] Other tasks never run the check
- [ ] The reviewer still reviews a rules task; its prompt says that the task may not relax a rule
- [ ] `docs/agent-workflow.md` describes the task type; the design text it replaces is removed
- [ ] Tests cover validator, path check, a relaxed rule, a valid new rule and the missing folder, without running dotnet
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Starting a rules task from a blocker (C-031)
- New architecture rules
- The folder name as configuration of the project (reusable flow)
