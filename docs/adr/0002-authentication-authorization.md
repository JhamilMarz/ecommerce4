# 0002 — Keycloak, local JWT validation, permission cache

**Status:** Accepted (2026-12-14)

## Context
Security is the MVP focus. Products must not call the platform on every request. Infra is limited (no Redis). Alternatives evaluated: OpenIddict embedded (no extra container, but login/MFA/reset built by us), Zitadel (lighter, other ecosystem).

## Decision
- **Keycloak 26.x**, one realm, **Organizations = tenants**. Container memory limit ~768 MB; its own DB in the shared Postgres instance.
- Superadmin: realm role `platform-admin`, no organization.
- SPA: OIDC authorization code + PKCE. Services: client credentials for `/internal/*`.
- Access token lifetime 5 min. Claims: `sub`, `organization`, `roles` (tenant role ids, synced by Access as a user attribute), `locale`, `zoneinfo`. No permission list in the token.
- Every service validates JWTs **locally** (JWKS cached by the JWT handler).
- Permissions: role→permissions map per tenant cached in memory with `HybridCache` (TTL 5 min); on miss, one call to platform `/internal/access/...`. `Platform.Auth` hides all of this behind `.RequirePermission("x.y.z")`.
- No Keycloak Authorization Services (UMA): it calls Keycloak per request.
- Data Protection keys persisted in Postgres.

## Consequences
- + Zero calls to Keycloak/platform per request in steady state.
- + MFA, password reset, brute-force protection, localized login for free.
- − Permission/role changes take up to ~10 min (token lifetime + cache TTL). Accepted; add event-based invalidation if needed.
- − Keycloak is the largest container (~450–700 MB).

## Revisit when
More than one instance per service and cache misses become measurable → add Redis as HybridCache L2.
