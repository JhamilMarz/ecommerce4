---
id: E01-T006
title: Coverage threshold check
epic: E01
model: sonnet
commit: build(gate)
depends_on: [E01-T003]
---
## Goal
Coverlet writes one Cobertura file per test project. Merge them and enforce the thresholds per folder.
## Context (read only these)
- docs/conventions.md (Testing)
## Allowed paths
- orchestrator/coverage_check.py
- orchestrator/tests/test_coverage_check.py
## Notes
- Python standard library only; tests use `unittest`.
- A Cobertura `filename` is relative to one of the `<source>` entries in the same file (often `/`). Resolve it, then make it relative to the repository root.
- The module is not named `coverage.py`, to avoid shadowing the well-known package.
## Acceptance criteria
- [ ] Reads every `coverage.cobertura.xml` under a given results directory
- [ ] A line covered by any test project counts as covered (union by file and line number, not an average of rates)
- [ ] Line coverage >= 80% for `src/` and >= 70% for `samples/`; `tests/` and files under `obj/` are ignored
- [ ] A folder without coverable lines passes; no coverage file at all fails
- [ ] On failure prints the percentage per folder and the 10 files with most uncovered lines; exit code 1
- [ ] Unit tests cover the merge, both thresholds, the empty folder and the missing file cases
## Verification
python3 -m unittest discover -s orchestrator/tests
## Out of scope
- Running `dotnet test` (E01-T007)
