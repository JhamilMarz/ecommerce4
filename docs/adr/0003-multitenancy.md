# 0003 — Shared metadata + schema per tenant for business data

**Status:** Accepted (2026-12-14)

## Context
SaaS, ~1000 tenants expected, a user belongs to one tenant. Owner prefers schema-per-tenant isolation for business data. Superadmin needs cross-tenant views of platform metadata.

## Decision
- **Platform metadata** (tenants, roles, menus, exchange rates, platform audit): `platform` DB, one schema per module, `tenant_id` column.
- **Product business data**: product DB, **one schema per tenant** named `t_<tenant_key>` (immutable key, `[a-z0-9_]{3,30}`).
- One EF Core model per DbContext with unqualified tables; a `DbConnectionInterceptor` runs `SET search_path TO t_<key>` on connection open. Npgsql resets session state on return to the pool.
- **Never** use per-tenant connection strings (would create ~1000 pools) nor per-tenant EF models (memory).
- Tenant resolved from the `organization` claim; tenant→schema mapping cached in memory.
- **Tenant id = Keycloak organization id** (added 2026-12-21). The Tenants module creates the organization first and stores its id as the tenant id; the organization alias is the tenant key. The organization membership mapper adds the id, so the claim is `{"<key>": {"id": "<uuid>"}}` and services get key and id without a lookup.
- **Organization name = tenant key** (added 2026-12-22). Keycloak requires unique names and searches by name, not by alias. The tenant name is stored in our table and copied to the organization description. If the insert fails after the organization was created, the next attempt with the same key finds the organization and adopts its id.
- **Suspension** (added 2026-12-22): suspending a tenant disables its organization. Keycloak then rejects token refresh and issues tokens without the `organization` claim, so access ends within the access token lifetime (5 min) without a check per request.
- Provisioning: lazy on first request of a tenant + background runner that migrates every tenant schema, tracking versions in `public.tenant_schema_versions`. Migrations idempotent, resumable, expand/contract.

## Consequences
- + Strong isolation, easy per-tenant backup/restore/delete.
- + Single pool and single model keep memory flat.
- − Deploy migrations run ~1000 times; must be backward compatible while rolling.
- − ~1000 × tables per product: acceptable for Postgres, slower `pg_dump`.
