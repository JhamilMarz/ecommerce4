# CLAUDE.md

Guidance for Claude Code in this repo. Always start with /caveman full.

## What this is
SaaS **base platform** (auth, authorization, multi-tenancy, menus, audit, errors, i18n, currency) in .NET 10 + PostgreSQL + Keycloak + Docker. Business products (clinic, inventory, …) reuse it. Details: `docs/vision.md`.

## Current state
- Phase 0 (discovery) **done** → next: Phase 1, build `backlog/` from `docs/roadmap.md` epics.
- Repository stage **A** (monorepo, ProjectReference). Stage B trigger: ADR-0009 / `docs/roadmap.md`.
- No code yet: commands below are planned, created by epic E01.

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
| `src/BuildingBlocks/` · `src/Modules/<M>/` · `src/Host/` | platform code (each module has its own `CLAUDE.md`) |
| `samples/Products/` | sample product service |

## Commands (planned, E01)
- Build: `dotnet build Platform.slnx`
- Test all: `dotnet test Platform.slnx`
- Single test: `dotnet test tests/<Project> --filter "FullyQualifiedName~<Name>"`
- Format check: `dotnet format Platform.slnx --verify-no-changes`
- Dev stack: `docker compose -f deploy/docker-compose.yml up -d`
- Orchestrator: `python orchestrator/run.py`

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
10. Code and docs in English. Decisions change only via a new/updated ADR.
