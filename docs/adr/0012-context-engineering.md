# 0012 — Context engineering and serial agent orchestration

**Status:** Accepted (2026-12-14, principles added 2026-12-22)

## Context
More context → more errors and more tokens. Development is done by agents in series on one branch; the owner reviews only on failure.

## Principles
The flow and its prompts are a product of this repository, designed and reviewed like the code. Every change to them follows these, in this order:
1. **Automation, not owner work.** A problem is solved in the orchestrator, the gate, the backlog validator or a prompt, never with a manual step or a reminder. A stop that waits for the owner is a gap to close: whoever reports one also proposes how the flow would solve it alone. Today the owner still handles agent instructions (`.claude/`), architecture tests (until the rules task exists, see "After E04" in [agent-workflow.md](../agent-workflow.md)) and changes of decisions.
2. **Prevent the stop.** When one task blocks, fix the cause and check all pending tasks for the same problem before the flow continues.
3. **State in the repository.** What a later session needs is in git (docs, ADR, backlog), never in a conversation or in the memory of a tool.
4. **Few tokens by design.** Prefer a deterministic check to a prompt, a short prompt to a long one, and no agent run when its result is already known. Efficiency is judged on the design of the flow, not on single runs.
5. **Reusable in the next project.** The flow must start a new system from zero without meeting the same errors again. A lesson becomes a check, a prompt rule or a template of the flow, not a patch for one task; what depends on this project (paths, stack, commands) is configuration.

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
