---
id: C-072
title: Run only the tests of the changed projects in a task gate
epic: changes
model: sonnet
commit: perf(orchestrator)
depends_on: [C-069]
---
## Goal
Every task gate runs the whole test suite, also for a change that touches one module. Select the test projects that reference a changed project, directly or through other projects, and run only those; keep the full suite where it protects the most: the triage task of an epic, `gate.py --full`, CI and any change to shared build files. Coverage is checked only on a full run, because a partial run has partial reports.
## Context (read only these)
- docs/agent-workflow.md (Orchestrator, Operational concerns)
- orchestrator/gate.py (`_run_tests`, `_check_coverage`, `STEPS`, `run_gate`, `main`)
- orchestrator/run.py (`_run_gate` and its callers)
- orchestrator/tests/test_gate.py
- Platform.slnx
## Allowed paths
- orchestrator/gate.py
- orchestrator/run.py
- orchestrator/tests/**
- docs/agent-workflow.md
- .github/workflows/**
## Acceptance criteria
- [ ] Changed files: tracked changes against `HEAD` plus untracked files that git does not ignore
- [ ] A changed file belongs to the nearest folder above it with a `*.csproj`; the selection is every test project of `Platform.slnx` whose `ProjectReference` graph (globs such as `../../src/**/*.csproj` included) reaches a changed project, plus every changed test project; `Platform.Architecture.Tests` always runs
- [ ] Full run when: a changed file is outside every project folder and is a build file (`Directory.*.props`, `Directory.Build.rsp`, `global.json`, `Platform.slnx`, `*.editorconfig`, `BannedSymbols.txt`); `--full`; `CI` is set; or the task has `triage: true`
- [ ] Only files outside projects that are not build files (`docs/`, `backlog/`, `orchestrator/`) select no .NET tests; the architecture tests still run
- [ ] The coverage step runs only after a full run and prints `coverage: skipped (partial run)` otherwise
- [ ] The flaky-test rerun keeps working with the selection
- [ ] The gate metrics line (C-069) has `tests` `full` or the list of selected projects
- [ ] Unit tests with a temporary tree: module change selects its tests and host tests, building block change selects all that reach it, build file forces full, docs-only change selects only architecture tests, coverage skipped on partial
## Verification
python3 -m unittest discover -s orchestrator/tests
## Out of scope
- Selecting single tests inside a project
- Reusing test containers between runs
