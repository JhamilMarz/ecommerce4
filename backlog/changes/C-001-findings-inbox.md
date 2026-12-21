---
id: C-001
title: Findings inbox and epic triage
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: []
---
## Goal
Close the loop on what agents find while they work. Today the implementer's result (decisions, defects, conventions, denied commands, deferred work) is only printed, and the reviewer can only approve or reject, so every finding of a successful task is lost and gaps pile up between epics. The orchestrator must store every finding in `backlog/inbox.jsonl` in the same commit as the task, and one triage task per epic must empty the inbox by turning each entry into a change task or discarding it with a reason. Change tasks (`backlog/changes/C-<nnn>-*.md`) then run like any other task.
## Context (read only these)
- docs/agent-workflow.md (Phases, Task file, Orchestrator)
- orchestrator/run.py
- orchestrator/agents.py
- orchestrator/backlog.py
- orchestrator/tests/test_run.py
- orchestrator/tests/test_agents.py
- orchestrator/tests/test_backlog.py
- .claude/agents/implementer.md
- .claude/agents/reviewer.md
- .claude/skills/new-task/SKILL.md
## Allowed paths
- orchestrator/run.py
- orchestrator/agents.py
- orchestrator/backlog.py
- orchestrator/tests/**
- docs/agent-workflow.md
- .claude/agents/implementer.md (write to backlog/proposal/, see rule 7)
- .claude/agents/reviewer.md (write to backlog/proposal/, see rule 7)
- .claude/skills/new-task/SKILL.md (write to backlog/proposal/, see rule 7)
## Acceptance criteria
- [ ] Implementer rules: the result ends with a fenced block tagged `followups` holding a JSON list of `{"type", "text", "path"}`; `type` is one of `defect`, `convention`, `deferred`, `doc-drift`, `process` (denied command, missing permission, workflow problem); empty list when there is nothing. Rule 3 allows changing `backlog/index.json` only when the task's `Allowed paths` list it
- [ ] Reviewer rules: the JSON answer has an optional `notes` list of strings for findings that do not justify a rejection; `parse_review` returns them (empty when absent) and still accepts answers without `notes`
- [ ] `agents.py` has a function that reads the last `followups` block of an answer; when the block is missing or not valid JSON it returns one `unparsed` entry with the last 40 lines of the answer, so nothing is lost
- [ ] When a task passes review, `run.py` appends one JSON line per finding to `backlog/inbox.jsonl`: `{"task", "source": "implementer"|"reviewer", "type", "text", "path"}`, reviewer notes with type `review-note`. The lines are part of the task commit, also when the task goes to `approval` and is committed by `--approve`
- [ ] The path check treats `backlog/inbox.jsonl` like `backlog/index.json`: an agent may change it only when `Allowed paths` list it; the lines the orchestrator appends never count as a violation
- [ ] Front matter field `triage: true` marks the triage task of an epic. For such a task the orchestrator fails the attempt (step `inbox`, retried like a gate failure) while `backlog/inbox.jsonl` has entries after the implementer ran
- [ ] `backlog.py validate` reports every epic that has a `todo` task but no task with `triage: true`; epic `changes` is exempt
- [ ] Index entries whose `file` is under `changes/` load and run like epic tasks (test with a temporary backlog)
- [ ] `new-task` skill: a triage task may create change tasks and register them in `backlog/index.json`; the skill describes the triage task of an epic (`triage: true`, context `backlog/inbox.jsonl`, allowed `backlog/inbox.jsonl`, `backlog/changes/**`, `backlog/index.json`, depends on every other task of the epic)
- [ ] `docs/agent-workflow.md` describes the inbox, its line format, the triage task and change tasks; the orchestrator pseudo-code shows the inbox step
- [ ] Unit tests cover: findings stored on success, nothing stored on a blocked task, unparsed fallback, reviewer notes, triage fails while the inbox has entries, validator rule, path check on the inbox
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- Recovering the findings of E01 and E02 (C-002)
- Triage of the current inbox (E03-T011)
- Running tasks in parallel or notifications
