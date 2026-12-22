# Vision

## Purpose
A reusable **SaaS base platform** that solves the cross-cutting concerns once: authentication, authorization, multi-tenancy, menus, auditing, error support, localization, currency and structured logging.
Business **products** (clinic, inventory, e-commerce, …) are built as separate services that reuse the platform and focus only on their domain.

The project has a second product: the **programmatic flow that builds it** (orchestrator, gate, backlog and agent prompts). It must deliver epics without the owner in the loop and with few tokens. Principles: [ADR-0012](adr/0012-context-engineering.md).

## Users and roles
| Role | Scope | Description |
|---|---|---|
| Platform superadmin | Global | Owner of the SaaS. Manages tenants, base catalog, diagnostics. Keycloak realm role `platform-admin`, no organization. |
| Tenant admin | One tenant | Manages users, roles (created from the base catalog), menus, settings, exchange rates. |
| Tenant user / end customer | One tenant | Uses product features according to assigned roles. |

A user belongs to **exactly one** tenant.

## MVP scope (Platform v1.0)
- Authentication with Keycloak (OIDC + PKCE for the future Angular SPA; client credentials between services).
- Authorization: permission catalog declared by modules, tenant roles built from the catalog (create, enable/disable), user-role assignment.
- Tenant management: lifecycle, settings (language, time zone, local currency, reference currency), schema provisioning.
- Menus per tenant derived from the base catalog, filtered by permissions.
- Exchange rates per tenant (reference currency, usually USD, against local currency), entered daily.
- Audit trail with old/new values, **opt-in** for sensitive entities only.
- Error handling per RFC 9457 with stable error codes and a support `traceId`; error log store with 30-day retention.
- Structured JSON logs with basic trace correlation.
- Sample product service `samples/Products` proving that a new product can be added without changing the platform.
- Deployment on a single VPS with docker compose.

## Out of scope (for now)
- Frontend (later: Angular + PrimeNG + Tailwind, separate repo, consumes OpenAPI).
- Observability stack (OpenTelemetry collector, dashboards): after production.
- Redis, message broker, Kubernetes.
- Automatic exchange-rate providers; multi-currency accounting beyond local + reference.
- Users belonging to several tenants.

## Non-functional requirements
| Area | Target |
|---|---|
| Resources | Whole stack fits a VPS of 2–4 GB RAM / 2–4 cores. Initial budget ≈ 1.5 GB. Prefer source-generated, dependency-free, in-process solutions. |
| Scale | ~1000 tenants. Services stateless so they can scale horizontally later. |
| Performance | No synchronous call to the platform per request (local JWT validation + in-memory caches). |
| Security | HTTPS only, least privilege, no secrets in git, no PII in logs. |
| Quality | Test coverage ≥ 80% for platform code, ≥ 70% for products/samples. |
| Languages | Code and docs in English. Supported UI languages: `es`, `en`. |
