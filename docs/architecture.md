# Architecture

Decisions behind this document: [docs/adr](adr/README.md). "(planned, E<nn>)" marks what is not built yet, see [roadmap.md](roadmap.md).

## Containers (single VPS, docker compose)
Target picture. Today `deploy/docker-compose.yml` runs only `postgres`, `keycloak` and `mailpit` (development only: catches every email of Keycloak) for development, and `Platform.Host` runs on the developer machine. Caddy and the production compose are planned (E11), `products-api` too (E09).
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
.claude/                      skills/ and agents/ (implementer, reviewer, security-reviewer)
src/
  BuildingBlocks/
    Platform.SharedKernel/    Result, Error, ValidationError, Money (planned: entity base, domain events)
    Platform.Web/             ProblemDetails, exception handler, error_log writer, logging, health, TimeProvider,
                              IModule registration, Mediator behaviors (planned: manifest registration, E06)
    Platform.Auth/            JWT validation, ICurrentUser, RequirePermission/RequirePlatformAdmin, IPermissionChecker + permission cache
                              (planned: service-to-service tokens, E09)
    Platform.MultiTenancy/    ITenantContext, AddTenantDbContext (search_path interceptor), CreateTenantScope, tenant schema migrator,
                              lazy provisioning, startup migration runner, optional ITenantDirectory
    Platform.Persistence/     module DbContext registration, startup migration of module schemas (ADR-0013), paging
                              (planned: audit interceptor and outbox, E08)
    Platform.Keycloak/        Keycloak Admin API access: options, service account token, typed HttpClient
    Platform.Testing/         PostgreSQL and Keycloak Testcontainers fixtures, fake JWT issuer (FakeJwtIssuer)
                              API and rules per block: src/BuildingBlocks/*/CLAUDE.md
  Modules/
    Tenants/, Identity/       (planned: Access E06, Currencies E07, Audit and Diagnostics E10)
      Platform.Modules.X/             internal implementation (+ CLAUDE.md)
      Platform.Modules.X.Contracts/   public DTOs and integration events (only thing other modules may reference)
  Host/Platform.Host/         composition root of platform-api
samples/Products/             (planned, E09) sample product service (own host, own DB, schema-per-tenant)
tests/                        one test project per module/building block, mirroring folders
deploy/                       docker-compose.yml, env template, postgres/init, keycloak realm (planned: Caddyfile, E11)
```

## Platform modules
| Module | Responsibility |
|---|---|
| Tenants | Tenant lifecycle (create, get, list, suspend, activate), settings (locale, time zone, local currency, reference currency), Keycloak organization provisioning. |
| Identity | Users of a tenant through the Keycloak Admin API (invite by email, send again, get, list, update, disable, enable); the platform admin invites the first user of a tenant. No database schema (ADR-0015). |
| Access (planned, E06) | Permission catalog (from module manifests), tenant roles, user-role assignments (synced to Keycloak), tenant menus, internal permission map endpoint. |
| Currencies (planned, E07) | ISO 4217 catalog, daily exchange rates per tenant (reference → local). |
| Audit (planned, E10) | Query of platform audit entries. Writing will be done by `Platform.Persistence` (E08). |
| Diagnostics (planned, E10) | Query of `error_log` by `traceId`/tenant; daily purge (30 days). |

## Module anatomy (vertical slices)
```
Platform.Modules.Tenants/
  CLAUDE.md                     L1 context: boundaries, patterns, golden slice
  TenantsModule.cs              DI registration, endpoint mapping (planned, E06: manifest with permissions + menu items)
  Domain/                       entities, TenantsErrors.cs, TenantsPermissions.cs
  Features/CreateTenant/        CreateTenantEndpoint.cs, CreateTenant.cs (command + handler + validator)
  Organizations/                ITenantOrganizations and its Keycloak client (on Platform.Keycloak)
  Persistence/                  DbContext, design-time factory, configurations, Migrations/
```
- Everything `internal` except the module entry point. Cross-module access only through `.Contracts` (DTOs, integration events) — enforced by architecture tests.
- A module with data owns one Postgres schema in the platform database; no cross-schema joins. Identity has none: users live only in Keycloak (ADR-0015).
- Identity: routes under `/api/identity/users` for tenant users with a permission (tenant from the token); `/api/identity/tenants/{tenantId}/users` for the platform admin.
- Tenants: routes under `/api/tenants` for the platform admin; `/api/tenants/current/settings` for tenant users with a permission. The tenant id is the Keycloak organization id. Suspending disables the organization (ADR-0003).

## Request flow and authorization (no call to the platform per request)
The menu (E06) and the product service (E09) are planned.
```
SPA ─ login OIDC+PKCE ─► Keycloak                (once per session + refresh)
SPA ─ GET /api/me/menu ─► platform-api            (once per session)
SPA ─ Bearer JWT ───────► products-api
        ├ validate signature locally (JWKS cached by the JWT handler)       → 0 calls
        ├ tenant = `organization` claim → schema name (memory cache)
        └ permissions = token `roles` → role→permissions map of the tenant
             (HybridCache in memory, TTL 5 min; miss → `IPermissionSource`: in platform-api the Access module (E06), in a product 1 call to platform /internal (E09))
```
- Token claims: `sub` (user id), `organization` (`{"<tenant key>": {"id": "<tenant id>"}}`, ADR-0003), `roles` (tenant role ids; mapper planned, E06), `locale`, `zoneinfo`. **No permission list in the token.**
- Access module is the source of truth for role assignments and syncs them to a Keycloak user attribute mapped into `roles`.
- Changes become effective within the access token lifetime (5 min) + cache TTL (5 min).
- Service-to-service: Keycloak client credentials, token cached until shortly before expiry, `/internal/*` endpoints only.
- Keycloak Admin API (`Platform.Keycloak`): only for management operations, such as creating or suspending a tenant, or managing its users.
- Product services register their **manifest** (permissions, menu items) once at startup via an idempotent upsert.

## Data
| Data | Location | Tenant isolation |
|---|---|---|
| Platform metadata (tenants; planned: roles, menus, rates, platform audit) | `platform` DB, schema per module | `tenant_id` column (`tenants.tenants`: its `id`) |
| Product business data (planned, E09) | product DB (e.g. `products`) | **schema per tenant** `t_<tenant_key>` |
| Error log | `ops` DB, `diagnostics.error_log` | `tenant_id` column |
| Keycloak | `keycloak` DB | Keycloak organizations |

- Module schemas are migrated by the host at startup, in the background; `/health/ready` answers 503 until done (ADR-0013).
- One EF Core model per product DbContext; a connection interceptor runs `SET search_path` per tenant (one connection pool, no per-tenant model).
- Tenant schemas are provisioned lazily on first use and migrated by a background runner tracking versions per schema in `public.tenant_schema_versions` of the product database. An `ITenantDirectory`, if the host registers one, adds the tenants never provisioned.

## Cross-cutting
| Concern | Approach | ADR |
|---|---|---|
| CQRS | `Mediator` (source-generated) + pipeline behaviors (validation, logging) | 0004 |
| Errors | `Result<T>` for expected errors, RFC 9457 Problem Details, error codes, `traceId` | 0006 |
| Events (planned, E08) | Outbox table in Postgres + background dispatcher, `IEventBus` abstraction | 0005 |
| Cache | `HybridCache`, memory only (Redis L2 later) | 0002 |
| Logs | Built-in JSON console logger, scopes with service name, traceId and, after authentication, `TenantId`/`UserId` (ids only) | 0007 |
| Audit (planned, E08) | Opt-in `IAudited` entities, old/new values, same transaction | 0010 |
| i18n / time / money | UTC, IANA zones, ISO 4217 `Money`, codes translated in the client | 0008 |
| Background jobs | `BackgroundService` + `PeriodicTimer` | 0005 |
| Data Protection keys (planned) | Persisted in Postgres | 0002 |
| Rate limiting (planned) | ASP.NET Core rate limiter (in-memory) | — |
| Health | `/health/live`, `/health/ready` | — |
| Images (planned, E11) | `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra` (ICU + tzdata) | 0008 |
