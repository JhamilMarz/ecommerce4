---
id: C-027
title: Five-minute cache and smaller start context for agents
epic: changes
model: sonnet
commit: perf(orchestrator)
depends_on: [C-026]
---
## Goal
Writing the prompt cache was 54 % of the agent cost of E04. On a subscription Claude Code writes it for one hour, at 1.6 times the price of five minutes, but the longest pause between two requests of an agent was 150 seconds. Agents also load bundled skills and a git status they never use. Start agents with the five-minute cache and without those parts.
## Context (read only these)
- orchestrator/agents.py (_execute, constants)
- orchestrator/tests/test_agents.py
- docs/agent-workflow.md (Models, effort and limits; Operational concerns)
- CLAUDE.md
## Allowed paths
- orchestrator/agents.py
- orchestrator/tests/test_agents.py
- docs/agent-workflow.md
- CLAUDE.md
## Notes
- Environment variables, checked on Claude Code 2.1.356: `CLAUDE_CODE_PROMPT_CACHE_TTL=5m`, `CLAUDE_CODE_DISABLE_BUNDLED_SKILLS=1`, `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1`. An agent then started with 11.2k tokens instead of 14.6k, all written to the five-minute cache. Skills in `.claude/skills/` stay available.
- Only for agent processes. The interactive sessions of the owner have long pauses, so one hour is cheaper there: change no settings file.
## Acceptance criteria
- [ ] Every agent process gets the three variables, also when the environment of `run.py` has other values for them; a test reads them from a child process
- [ ] `CLAUDE.md` asks for `/caveman full` only in interactive sessions, in the same line as today
- [ ] "Models, effort and limits" states the cache lifetime, the reason and when to review it: a command or gate run that comes near five minutes
- [ ] The row on `/caveman full` of "Operational concerns" is `Done`
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/backlog.py validate
## Out of scope
- `--bare` or another system prompt: they also drop `CLAUDE.md` loading
- Cache settings of interactive sessions
