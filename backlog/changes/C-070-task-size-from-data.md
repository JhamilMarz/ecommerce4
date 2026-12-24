---
id: C-070
title: Size tasks from measured rework and flag tasks out of range
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-069]
---
## Goal
The size rule (roughly 300 changed lines) is a guess. Measured on 73 tasks of E03 to E05 and changes: below 100 lines rework was 7 % but each task still paid a whole cycle; 100 to 600 lines 5 to 13 %; above 600 lines 60 %. Replace the guess with a range taken from the data, keep measuring it per task, and flag tasks out of range in the efficiency report so the rule is revised when the data changes.
## Context (read only these)
- docs/agent-workflow.md (Task file, Operational concerns: Metrics, Efficiency report)
- .claude/skills/new-task/SKILL.md (step 3)
- orchestrator/run.py (commit of a task, metrics lines)
- orchestrator/efficiency.py
- orchestrator/tests/test_efficiency.py
## Allowed paths
- orchestrator/run.py
- orchestrator/efficiency.py
- orchestrator/tests/**
- docs/agent-workflow.md
- .claude/skills/new-task/SKILL.md (write to backlog/proposal/, see rule 7)
## Acceptance criteria
- [ ] When a task is committed, the orchestrator adds one metrics line `role` `commit` with `task`, `files` and `changed_lines` (insertions plus deletions of the task commit, without `backlog/metrics.jsonl` and `backlog/inbox.jsonl`)
- [ ] `efficiency.py --sizes` prints, over all tasks with a `commit` line, the count, rework share and median agent minutes per size bucket (`<100`, `100-299`, `300-599`, `600+`), and lists the done tasks of the selected group below 100 or from 600 lines
- [ ] `commit` lines never count as cost, rework or time
- [ ] Task file rule in `docs/agent-workflow.md` and step 3 of the skill: aim for 100 to 500 changed lines; split above 600; merge work below 100 lines into a neighbouring task of the same module, unless it is a blocker fix or a rules task; the numbers cite the measurement and `efficiency.py --sizes`
- [ ] Unit tests: changed lines exclude the two backlog files, buckets, flags, `commit` lines left out of cost
## Verification
python3 -m unittest discover -s orchestrator/tests
## Out of scope
- Blocking a task by size at run time (the size is only known after the work)
- Grouping triage findings (C-071)
