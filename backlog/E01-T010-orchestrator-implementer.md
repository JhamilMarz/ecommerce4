---
id: E01-T010
title: Orchestrator implementer loop
epic: E01
model: opus
commit: feat(orchestrator)
depends_on: [E01-T007, E01-T009]
---
## Goal
Run one task at a time: a fresh implementer agent, then the gate, with bounded retries and a clear stop when it cannot finish.
## Context (read only these)
- docs/agent-workflow.md (Rules for agents, Orchestrator)
- docs/adr/0012-context-engineering.md
- orchestrator/backlog.py
- orchestrator/gate.py
## Allowed paths
- orchestrator/run.py
- orchestrator/agents.py
- orchestrator/tests/**
- .claude/agents/implementer.md
## Notes
- Check the flags with `claude --help`; do not assume them.
## Acceptance criteria
- [ ] Refuses to start if the git working tree is dirty or the backlog is invalid
- [ ] Each attempt is a new `claude -p` process with the task's model, the prompt (task file + agent rules) and a limited `--allowedTools`; never `bypassPermissions`; agents cannot commit or push
- [ ] After each attempt, changed files (tracked and untracked) are compared with `Allowed paths`; a violation counts as a failed attempt
- [ ] Gate failure feeds back only the trimmed output; at most 2 retries after the first attempt
- [ ] When retries run out, or the agent process fails or exceeds its timeout: write `backlog/<id>.failure.md` (step, trimmed output, attempts), set `blocked`, leave the changes in the working tree, exit non-zero
- [ ] `--dry-run` prints the next task and the prompt without calling an agent; `--once` stops after one task
- [ ] Unit tests use a fake agent and a fake gate: success, retry then success, retries exhausted, path violation, timeout
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/run.py --dry-run
## Out of scope
- Reviewer and commit (E01-T011): until then a green gate stops with a message and leaves the task `doing`
