# Agent workflow

How the system is built with agents. Decision: [ADR-0012](adr/0012-context-engineering.md).

## Phases
| Phase | Input | Output |
|---|---|---|
| 0 Discovery | questions to the owner | `docs/*`, ADRs, `CLAUDE.md` (done) |
| 1 Decomposition | docs + roadmap epics | `backlog/index.json` + one file per task |
| 2 Execution | backlog | one commit per task on `main` |
| Change mode | bug / small improvement | `backlog/changes/C-xxx.md` → straight to phase 2. If it changes architecture, write/update an ADR first. |

## Context levels
| Level | File | Loaded | Max size |
|---|---|---|---|
| L0 | `CLAUDE.md` (root) | always | ~80 lines |
| L1 | `src/**/CLAUDE.md` per module | automatically when working in that folder | ~40 lines |
| L2 | `docs/*.md`, ADRs | only when the task lists them | short |
| L3 | `.claude/skills/*` | only when the procedure is used | — |
| L4 | `backlog/<task>.md` | injected by the orchestrator | 1 screen |

### Rules for agents
1. Read the task, then only the files in its `Context` section. Explore further only if blocked, and say why in the result.
2. Copy the golden slice named in the module `CLAUDE.md`.
3. Touch only paths listed in `Allowed paths`. Never modify building blocks from a module task.
4. Do not write status or history into docs; state lives in `backlog/index.json` and git.
5. If a new reusable convention appears, propose it in the task result; a human or a change task updates docs.

## Task file (`backlog/E04-T002-create-tenant.md`)
```markdown
---
id: E04-T002
title: Create tenant
epic: E04
model: sonnet            # opus = decomposition/hard design, sonnet = default, haiku = mechanical
commit: feat(tenants)    # type(scope) used by the orchestrator for the commit message
depends_on: [E03-T005]
---
## Goal
One paragraph: what and why.
## Context (read only these)
- src/Modules/Tenants/CLAUDE.md
- docs/adr/0003-multitenancy.md
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
## Acceptance criteria
- [ ] POST /api/tenants with valid body → 201 + Location
- [ ] duplicate key → 409 TENANT.KEY_TAKEN
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests --filter "FullyQualifiedName~CreateTenant"
## Out of scope
- Keycloak provisioning (E04-T003)
```
Task size: one commit, roughly ≤ 300 changed lines, verifiable by tests. Prefer vertical slices.

## `backlog/index.json`
```json
{ "tasks": [ { "id": "E04-T002", "file": "E04-T002-create-tenant.md", "status": "todo", "depends_on": ["E03-T005"] } ] }
```
Statuses: `todo`, `doing`, `approval`, `done`, `blocked`.

## Orchestrator (`orchestrator/run.py`, Python stdlib only)
```
loop: pick first `todo` task whose depends_on are all `done`
  status = doing
  implementer: new `claude -p` process (fresh context), model from task,
               prompt = task file + agent rules, limited --allowedTools
  gate: build (no warnings) → format check → tests (with architecture tests) → coverage → orchestrator tests
     fail → feed back only the relevant error lines (trimmed), retry ≤ 2
     retry changed nothing → stop retrying, same as below
     still failing → write backlog/<id>.failure.md, status = blocked, STOP and notify owner
  reviewer: new process, diff vs acceptance criteria + allowed paths + ADRs → approve / reject with reasons (counts as a retry)
  task proposes `.claude/` changes → status = approval, STOP and notify owner
  commit "<type>(<module>): <title> [<id>]", status = done
```
The owner only intervenes on `blocked` and `approval`.

- `blocked`: the failure file has the last error and the last answer of the implementer.
- `approval`: agents cannot write to `.claude/`, because those files are their own instructions. The implementer writes the new version to `backlog/proposal/` and the reviewer checks it as part of the diff. `python3 orchestrator/run.py --approve <id>` shows the change, asks, applies it, runs the gate and commits.

## Skills (`.claude/skills/`, created in E01)
- `new-slice` — scaffold a feature folder from the golden slice.
- `new-module` — module project, `.Contracts`, `CLAUDE.md`, manifest, schema, test project, architecture test registration.
- `add-migration` — EF Core migration for a module or tenant schema.
- `new-task` — write a task file in the format above.

## Frontend (later, separate repo)
The backend publishes `openapi.json`; the Angular repo generates its TypeScript client from it. Frontend agents never read C# code. The frontend repo has its own L0 `CLAUDE.md` (Angular, PrimeNG, Tailwind via `tailwindcss-primeui`, Transloco) and a golden page (list + form).
