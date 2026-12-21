# 0012 — Context engineering and serial agent orchestration

**Status:** Accepted (2026-12-14)

## Context
More context → more errors and more tokens. Development is done by agents in series on one branch; the owner reviews only on failure.

## Decision
- **Layered context** L0–L4 (root `CLAUDE.md` ≤ ~80 lines, module `CLAUDE.md` ≤ ~40 lines, docs/ADRs on demand, skills on demand, task file injected). See [agent-workflow.md](../agent-workflow.md).
- **Vertical slices** so a feature lives in one folder; a **golden slice** per module is the pattern to copy.
- **Tasks declare their context** (`Context`) and **allowed paths**; agents do not explore by default.
- **Rules enforced by tools**, not prompts: analyzers, `dotnet format`, architecture tests, coverage gate.
- **Fresh context per task**: each agent is a new `claude -p` process; state lives in `backlog/index.json` and git, never in conversations.
- **Trimmed feedback**: the gate passes only relevant error lines on retry.
- **Model per task**: opus for decomposition/hard design, sonnet default, haiku for mechanical work.
- **Hard boundaries between repos** in Stage B (ADR-0009): product agents see `PLATFORM.md`, not platform source.
- **Frontend via contract**: Angular repo consumes generated OpenAPI client; frontend agents never read backend code.
- Orchestrator: Python stdlib, serial, ≤ 2 retries, stops and writes `<id>.failure.md` on failure.
- **Owner approval for agent instructions**: agents never write to `.claude/`. They propose the change, the reviewer checks it and the owner applies it with `run.py --approve`.

## Consequences
- + Lower token use, fewer hallucinated structures, predictable diffs.
- − Requires discipline writing tasks (Context, Allowed paths, Verification).

## Revisit when
Serial execution becomes the bottleneck → parallel agents with git worktrees on independent tasks.
