# Roadmap

## Current state
- **Phase:** 0 (discovery) done. Phases 1 and 2 run epic by epic. Epic and task status: `backlog/index.json`.
- **Repository stage:** **A** — monorepo with ProjectReference (ADR-0009).

## Milestones (draft epics, refined in Phase 1)
| Epic | Content |
|---|---|
| E01 Skeleton & tooling | `Platform.slnx`, build props, analyzers, CI (GitHub Actions), docker compose dev, gate script, architecture tests, orchestrator v1 |
| E02 Web foundation | SharedKernel (Result, Error, Money), TimeProvider, Problem Details, error_log writer, logging, health, module registration (`IModule`, `AddModules`/`MapModules`), Mediator behaviors (validation, failure logging) |
| E03 Auth & multi-tenancy | JWT validation, current user/tenant, RequirePermission, permission cache, search_path interceptor, tenant migration runner, fake JWT for tests |
| E04 Tenants | lifecycle, settings, Keycloak organization provisioning — **golden slice: CreateTenant**. Carried from E03: create the Keycloak realm `platform` and audience `platform-api` (or change `appsettings.Development.json` and README); give the startup migration runner an optional list of tenants (`ITenantDirectory`), because tenants never provisioned have no row in `public.tenant_schema_versions` |
| E05 Identity | users via Keycloak Admin API: invite by email, list, update, disable. Decisions: ADR-0015 |
| E06 Access | manifests, catalog, roles, assignments sync, menus, `/me/menu`, internal permission map. Carried from E03: register an `IPermissionSource` in platform-api, or the first permission check throws. Carried from E04: seed the base roles of a new tenant (ADR-0011) without the outbox, which comes in E08: decide between an idempotent step on first use and moving E08 earlier. Until the source exists, `GET`/`PUT /api/tenants/current/settings` answer 500 to tenant users in a real run. Carried from E05: mapper of the claim `roles` in the realm (the attribute exists, the token does not have it); role of the first user of a tenant; protect the last administrator of a tenant, decide whether user writes reject a disabled caller whose token is still valid (it can disable or enable others), and how a locked-out tenant is recovered; the task that writes `roles` must serialize or re-check writes per user (`UpdateAsync` reads and writes back all attributes); release a pending invitation (remove the user), so an address claimed by another tenant is freed; in the end-to-end fixture replace the fake roles with real ones |
| E07 Currencies | ISO 4217 catalog, daily exchange rates per tenant. Carried from E04: check the currencies of a tenant against the catalog (today only the format) |
| E08 Outbox & audit | outbox dispatcher, audit interceptor (old/new values). Carried from E04: make the `Tenant` entity `IAudited`. Carried from E05: audit of user changes, which have no entity (ADR-0015); find users that a failed or parallel invitation left in two tenants or half done (today only an `Error` log when the undo fails) |
| E09 Sample Products | separate host, schema per tenant, audited `Product`, uses rates and permissions. Carried from C-038: the product host needs the endpoint access check of `tests/Platform.Host.Tests/EndpointAccessCheck.cs` (move it to `Platform.Testing`). Carried from E03: HTTP `IPermissionSource` and service-to-service tokens. Carried from E04: `GET /internal/tenants` in platform-api and an `ITenantDirectory` that calls it, for the startup migration runner. Also from E03: the product database user needs CREATE on the database (schemas) and on `public` (`tenant_schema_versions`), which PostgreSQL 15+ no longer grants by default: check the deploy init scripts |
| E10 Diagnostics & Audit queries | error_log query + 30-day purge, audit query |
| E11 VPS deployment | Caddy, production compose, memory limits, Postgres backups. Carried from E04: production realm and hostname (the dev realm has `sslRequired=external` and the password-grant client `platform-dev`); give `platform-api` the `Platform:Keycloak` settings; automated smoke test of compose + host start (no agent has run the README steps); if PostgreSQL moves to another host, set Npgsql `Tcp Keepalive` (module migrations have no command timeout). Carried from E05: real SMTP server and sender for the realm, with TLS and authentication from the environment and no fallback to Mailpit; `KC_HOSTNAME`, so email links are reachable; brute force limits, `admin-cli` disabled in the realm `platform`; an `email` the user changes in Keycloak is verified or not editable (today no `verifyEmail`); rate limiting, above all of invitations; advisory and update check of the pinned images. Carried from ASVS: TLS 1.2/1.3, cipher suites and public certificates (V12.1.1, V12.1.2, V12.2.1, V12.2.2); no `.git` in images, debug modes off, no directory listing, Keycloak admin, metrics and health not exposed (V13.4.1–3, V13.4.5); no `platform-dev` or other development function (V15.2.3); security headers at the proxy (V3); redact query strings in access logs (V14.2.1); decide one hostname or one per application (V3.5.4) |
| **Platform v1.0** | tag `v1.0.0` |

## Deferred decisions and their triggers
A decision moves forward only when its trigger is met; then update the ADR status and this table.

| Decision | Trigger | Action | ADR |
|---|---|---|---|
| **Stage B: repo per product + packages** | Platform v1.0 tagged **and** first real product (not sample) starts | `dotnet pack` building blocks → **GitHub Packages (private)**; local folder feed with `-dev` versions for simultaneous work; `dotnet new` product template with `PLATFORM.md` | 0009 |
| Redis as HybridCache L2 | > 1 instance of a service and cache misses produce measurable load | add L2, no code change in modules | 0002 |
| Message broker | cross-service events needed beyond lazy provisioning / feed polling, or fan-out volume | RabbitMQ transport behind `IEventBus` | 0005 |
| Observability stack | production go-live done (Phase 2) | OpenTelemetry exporter + collector + dashboards | 0007 |
| Extract a module to its own service | one module dominates CPU/memory of its host consistently | move module to own host; it already talks through contracts/events | 0001 |
| Automatic exchange rates | tenants request it | background job per provider | 0008 |
| Verifiable security (ASVS level 2) | E04 done (met) | C-036 to C-043, before E05; image and application scans with E11 | 0014 |
| Token efficiency of the flow and its prompts | At the close of each epic | compare its row with the previous epic (`python3 orchestrator/efficiency.py`); review the design of `orchestrator/run.py` and `.claude/agents/*`; gaps marked "After E04" in `docs/agent-workflow.md` (Operational concerns) | 0012 |
| ASVS `open` rows with no epic | Before decomposing E06 | give each `open` row of `docs/security/asvs/` an epic or change task; the owner decides what needs an ADR (WebRTC, MFA, session policy, rate limits, hostnames); all closed before v1.0 | 0014 |
| Parallel agents | serial execution is the bottleneck | one agent per independent task; how to isolate them is decided then | 0012 |
| Frontend repo | backend v1.0 API stable | Angular + PrimeNG + Tailwind repo, client generated from OpenAPI | 0012 |
