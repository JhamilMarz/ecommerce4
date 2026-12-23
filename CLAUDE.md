# CLAUDE.md

Guidance for Claude Code in this repo. In interactive sessions only, always start with /caveman full.

Never create a git worktree without asking me first.

## What this is
SaaS **base platform** (auth, authorization, multi-tenancy, menus, audit, errors, i18n, currency) in .NET 10 + PostgreSQL + Keycloak + Docker. Business products (clinic, inventory, …) reuse it. Details: `docs/vision.md`.

## Current state
- Phase 0 (discovery) **done**. Phases 1 (decomposition) and 2 (execution) run epic by epic, see `docs/roadmap.md`; task status: `backlog/index.json`.
- Repository stage **A** (monorepo, ProjectReference). Stage B trigger: ADR-0009 / `docs/roadmap.md`.

## Map
| Path | Content |
|---|---|
| `docs/architecture.md` | containers, layout, modules, request/auth flow, data |
| `docs/conventions.md` | coding rules, naming, slices, testing, git, Definition of Done |
| `docs/errors.md` | Problem Details format, error codes, error log |
| `docs/agent-workflow.md` | phases, context levels, task format, orchestrator |
| `docs/roadmap.md` | epics, deferred decisions + triggers |
| `docs/adr/` | decisions (index in `README.md`) |
| `backlog/` | tasks + `index.json` status |
| `src/BuildingBlocks/*/CLAUDE.md` | API and rules of each building block |
| `src/Modules/<M>/` · `src/Host/` | platform code (each module has its own `CLAUDE.md`) |
| `samples/Products/` | sample product service (planned, E09) |

## Commands
- Gate (all checks a commit must pass): `python3 orchestrator/gate.py`
- Build: `dotnet build Platform.slnx`
- Test all: `dotnet test Platform.slnx` (needs Docker: tests start PostgreSQL with Testcontainers; the gate too)
- Single test: `dotnet test tests/<Project> --filter "FullyQualifiedName~<Name>"`
- Format check: `dotnet format Platform.slnx --verify-no-changes`
- Dev stack (needs `deploy/.env`, see `README.md`): `docker compose -f deploy/docker-compose.yml up -d`
- Orchestrator: `python3 orchestrator/run.py` (`--dry-run` prints the next task, `--once` runs one task, `--resume ID` retries a blocked task with its changes)
- Efficiency per epic (cost, rework, stops): `python3 orchestrator/efficiency.py` (`--group E04`)

## Golden rules
1. Read only what your task lists in `Context`; touch only `Allowed paths`.
2. Copy the module's golden slice; one feature = one folder (endpoint + command/handler/validator).
3. Expected failures → `Result` + error code; never throw for them. See `docs/errors.md`.
4. Modules talk only via `.Contracts` / events. No cross-schema joins.
5. No per-request calls to platform/Keycloak: local JWT + cached permissions.
6. UTC + `TimeProvider`; `Money` + `decimal`; API returns codes, client translates.
7. No new NuGet packages without reason; never commercial-license ones (MediatR ≥13, AutoMapper ≥15, MassTransit ≥9).
8. No secrets or personal data in code, logs, or commits.
9. Resource efficiency first: no Redis/broker/observability containers until their roadmap trigger.
10. The programmatic flow (orchestrator, prompts, backlog) is a product too, to be reused in other projects: security first (ADR-0014), then automation: propose the automated solution, except where ADR-0012 leaves the decision to a person; keep state in the repo; spend few tokens. See ADR-0012, "Principles".
11. Code and docs in English. Decisions change only via a new/updated ADR.
