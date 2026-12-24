# 0012 — Context engineering and serial agent orchestration

**Status:** Accepted (2026-12-14, principles added 2026-12-22)

## Context
More context → more errors and more tokens. Development is done by agents in series on one branch; the owner reviews only on failure.

## Principles
The flow and its prompts are a product of this repository, designed and reviewed like the code. Every change to them follows these, in this order:
1. **Security before automation.** The flow is safe itself and builds applications whose security can be proven ([ADR-0014](0014-verifiable-security.md)). No automation removes or relaxes a check.
2. **Automation, not owner work.** A problem is solved in the orchestrator, the gate, the backlog validator or a prompt, never with a manual step or a reminder. A stop that waits for the owner is a gap to close: whoever reports one also proposes how the flow would solve it alone. The exceptions are in "Where a person decides".
3. **Prevent the stop.** When one task blocks, fix the cause and check all pending tasks for the same problem before the flow continues.
4. **State in the repository.** What a later session needs is in git (docs, ADR, backlog), never in a conversation or in the memory of a tool.
5. **Few tokens by design.** Prefer a deterministic check to a prompt, a short prompt to a long one, and no agent run when its result is already known. Efficiency is judged on the design of the flow, not on single runs, with five measures per epic (`orchestrator/efficiency.py`): **cost per finished task** (cost of all runs, also of unfinished tasks, divided by the tasks `done`), **rework share** (cost of the runs after the first implementer, reviewer and security reviewer run of each task) **stops that need the owner** (blocked tasks), **time** (wall-clock, agent and gate hours, median minutes per finished task) and **gate share** (gate time of agent plus gate time). The cost is an estimate at list price, not the plan quota.
6. **Reusable in the next project.** The flow must start a new system from zero without meeting the same errors again. A lesson becomes a check, a prompt rule or a template of the flow, not a patch for one task; what depends on this project (paths, stack, commands) is configuration.

### Where a person decides
Full automation is not the goal. A step is automatic when a check can prove its result **and** git can undo it. A person decides when a step changes the checks, gives access, or cannot be undone:

| Automatic | A person decides |
|---|---|
| Code, tests and docs inside `Allowed paths` | Relaxing or removing a rule, a threshold or a security check |
| Retries, blocked tasks, triage of findings | Permissions and instructions of the agents (`.claude/`, allowed commands) |
| New architecture rules, or a fix that still detects every earlier violation | A new or changed decision (ADR), above all in authentication, permissions or tenant isolation |
| Dependency updates that pass the gate | Accepting a known vulnerability or a finding of the secret scan |
| Commit on the local branch | Real secrets, production, deleting data, publishing |

A decision for a person comes with a recommended answer and its evidence, and it should not stop tasks that do not depend on it (after E04).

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
Serial execution becomes the bottleneck → parallel agents on independent tasks. How to isolate them is decided then; git worktrees are not used without the approval of the owner.
