---
id: E01-T009
title: Backlog library
epic: E01
model: sonnet
commit: feat(orchestrator)
depends_on: [E01-T001]
---
## Goal
Read, validate and update the backlog, so the orchestrator and the `new-task` skill share one definition of a valid task.
## Context (read only these)
- docs/agent-workflow.md (Task file, index.json)
- backlog/index.json
- backlog/E01-T001-solution-skeleton.md (format example)
## Allowed paths
- orchestrator/backlog.py
- orchestrator/tests/test_backlog.py
## Notes
- Standard library only: parse the simple front matter (scalars and `[a, b]` lists) by hand, without YAML.
## Acceptance criteria
- [ ] Loads the index and task files: id, title, model, commit, depends_on, and the `Allowed paths` and `Verification` sections
- [ ] `next_task` returns the first `todo` task in index order whose dependencies are all `done`
- [ ] `set_status` accepts only `todo`, `doing`, `done`, `blocked`, and writes the index atomically, keeping one task per line
- [ ] `python3 orchestrator/backlog.py validate` reports: missing file, duplicate id, unknown dependency, cycle, unknown model, missing section, and index and file that differ in id or depends_on; exit code 1 if any
- [ ] `is_allowed(path, patterns)` supports exact paths and `**`; the trailing text in parentheses on a pattern line is ignored, and one line may hold several comma-separated patterns
- [ ] Unit tests cover each item; the real backlog validates
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Running agents (E01-T010)
