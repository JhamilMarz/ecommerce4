# Architecture

Decisions behind this document: [docs/adr](adr/README.md).

## Containers (single VPS, docker compose)
```
                 ┌──────────── Caddy (TLS, reverse proxy, ~30 MB) ────────────┐
 Browser/SPA ───►│  /auth/*  → keycloak     /api/*  → platform-api            │
                 │  /products/* → products-api   (/internal/* never exposed) │
                 └─────────────────────────────────────────────────────────────┘
 keycloak (26.x, mem limit ~768 MB)      platform-api (.NET 10)      products-api (.NET 10, sample)
              │                                 │                            │
              └──────────────── postgres (single instance) ─────────────────┘
                   databases: keycloak · platform · ops · products
```
- **platform-api**: modular monolith hosting the platform modules.
- **products-api**: a *product* service (modular monolith of its own). Every future product (clinic, inventory…) follows the same shape.
- **ops** database: shared diagnostics sink (`error_log`) written by every service. Replaced or complemented by an observability stack in phase 2.

## Repository layout (Stage A, see ADR-0009)
```
CLAUDE.md                     L0 context (always loaded)
docs/                         vision, architecture, conventions, errors, roadmap, agent-workflow, adr/
backlog/                      tasks for agents (see docs/agent-workflow.md)
orchestrator/                 Python runner for serial agents
.claude/                      skills/ and agents/ (implementer, reviewer)
src/
  BuildingBlocks/
    Platform.SharedKernel/    Result, Error, ValidationError, Money (planned: entity base, domain events)
    Platform.Web/             ProblemDetails, exception handler, error_log writer, logging, health, TimeProvider,
                              IModule registration, Mediator behaviors (planned: manifest registration, E06)
    Platform.Auth/            JWT validation, ICurrentUser, RequirePermission/RequirePlatformAdmin, IPermissionChecker + permission cache
                              (planned: service-to-service tokens, E09)
    Platform.MultiTenancy/    ITenantContext, AddTenantDbContext (search_path interceptor), CreateTenantScope, tenant schema migrator,
                              lazy provisioning and startup migration runner
    Platform.Persistence/     EF Core base, audit interceptor, outbox
    Platform.Testing/         PostgreSQL Testcontainers fixture, fake JWT issuer (FakeJwtIssuer)
                              API and rules per block: src/BuildingBlocks/*/CLAUDE.md
  Modules/
    Tenants/  Identity/  Access/  Currencies/  Audit/  Diagnostics/
      Platform.Modules.X/             internal implementation (+ CLAUDE.md)
      Platform.Modules.X.Contracts/   public DTOs and integration events (only thing other modules may reference)
  Host/Platform.Host/         composition root of platform-api
samples/Products/             sample product service (own host, own DB, schema-per-tenant)
tests/                        one test project per module/building block, mirroring folders
deploy/                       docker-compose.yml, Caddyfile, env templates
```

## Platform modules
| Module | Responsibility |
|---|---|
| Tenants | Tenant lifecycle (create, suspend), settings (locale, time zone, local currency, reference currency), Keycloak organization provisioning. |
| Identity | Users of a tenant through the Keycloak Admin API (invite, disable). Isolates the Keycloak dependency. |
| Access | Permission catalog (from module manifests), tenant roles, user-role assignments (synced to Keycloak), tenant menus, internal permission map endpoint. |
| Currencies | ISO 4217 catalog, daily exchange rates per tenant (reference → local). |
| Audit | Query of platform audit entries. Writing is done by `Platform.Persistence`. |
| Diagnostics | Query of `error_log` by `traceId`/tenant; daily purge (30 days). |

## Module anatomy (vertical slices)
```
Platform.Modules.Tenants/
  CLAUDE.md                     L1 context: boundaries, patterns, golden slice
  TenantsModule.cs              DI registration, endpoint mapping, manifest (permissions + menu items)
  Domain/                       entities, value objects, TenantsErrors.cs
  Features/CreateTenant/        CreateTenantEndpoint.cs, CreateTenant.cs (command + handler + validator)
  Persistence/                  DbContext, configurations, migrations
```
- Everything `internal` except the module entry point. Cross-module access only through `.Contracts` (DTOs, integration events) — enforced by architecture tests.
- Each module owns one Postgres schema in the platform database; no cross-schema joins.

## Request flow and authorization (no call to the platform per request)
```
SPA ─ login OIDC+PKCE ─► Keycloak                (once per session + refresh)
SPA ─ GET /api/me/menu ─► platform-api            (once per session)
SPA ─ Bearer JWT ───────► products-api
        ├ validate signature locally (JWKS cached by the JWT handler)       → 0 calls
        ├ tenant = `organization` claim → schema name (memory cache)
        └ permissions = token `roles` → role→permissions map of the tenant
             (HybridCache in memory, TTL 5 min; miss → `IPermissionSource`: in platform-api the Access module (E06), in a product 1 call to platform /internal (E09))
```
- Token claims: `sub` (user id), `organization` (`{"<tenant key>": {"id": "<tenant id>"}}`, ADR-0003), `roles` (tenant role ids), `locale`, `zoneinfo`. **No permission list in the token.**
- Access module is the source of truth for role assignments and syncs them to a Keycloak user attribute mapped into `roles`.
- Changes become effective within the access token lifetime (5 min) + cache TTL (5 min).
- Service-to-service: Keycloak client credentials, token cached until shortly before expiry, `/internal/*` endpoints only.
- Product services register their **manifest** (permissions, menu items) once at startup via an idempotent upsert.

## Data
| Data | Location | Tenant isolation |
|---|---|---|
| Platform metadata (tenants, roles, menus, rates, platform audit) | `platform` DB, schema per module | `tenant_id` column |
| Product business data | product DB (e.g. `products`) | **schema per tenant** `t_<tenant_key>` |
| Error log | `ops` DB, `diagnostics.error_log` | `tenant_id` column |
| Keycloak | `keycloak` DB | Keycloak organizations |

- One EF Core model per product DbContext; a connection interceptor runs `SET search_path` per tenant (one connection pool, no per-tenant model).
- Tenant schemas are provisioned lazily on first use and migrated by a background runner tracking versions per schema in `public.tenant_schema_versions` of the product database.

## Cross-cutting
| Concern | Approach | ADR |
|---|---|---|
| CQRS | `Mediator` (source-generated) + pipeline behaviors (validation, logging) | 0004 |
| Errors | `Result<T>` for expected errors, RFC 9457 Problem Details, error codes, `traceId` | 0006 |
| Events | Outbox table in Postgres + background dispatcher, `IEventBus` abstraction | 0005 |
| Cache | `HybridCache`, memory only (Redis L2 later) | 0002 |
| Logs | Built-in JSON console logger, scopes with service name, traceId and, after authentication, `TenantId`/`UserId` (ids only) | 0007 |
| Audit | Opt-in `IAudited` entities, old/new values, same transaction | 0010 |
| i18n / time / money | UTC, IANA zones, ISO 4217 `Money`, codes translated in the client | 0008 |
| Background jobs | `BackgroundService` + `PeriodicTimer` | 0005 |
| Data Protection keys | Persisted in Postgres | 0002 |
| Rate limiting | ASP.NET Core rate limiter (in-memory) | — |
| Health | `/health/live`, `/health/ready` | — |
| Images | `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra` (ICU + tzdata) | 0008 |
