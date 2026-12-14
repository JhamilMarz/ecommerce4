# 0011 — Module manifest for permissions and menus

**Status:** Accepted (2026-12-14)

## Context
Adding a module/product must not require editing the platform. Tenant admins build roles from a base catalog and enable/disable them; menus are per tenant with a base catalog.

## Decision
- Every module declares a **manifest in code**: permissions (`<module>.<resource>.<action>` + label key) and menu items (key, route, icon, required permission, order, parent).
- Platform modules: manifest synced to the Access catalog at startup.
- Product services: manifest sent once at startup to `POST /internal/access/manifests` (idempotent upsert keyed by service + content hash; skipped when unchanged).
- Tenant level: roles = sets of catalog permissions; tenant admin can create roles from the catalog and enable/disable existing ones. Base roles seeded per tenant on creation.
- Menus: base catalog from manifests; per-tenant overrides (enabled, order, custom label JSONB). `/api/me/menu` returns the menu filtered by the user's permissions, once per session.
- Permissions removed from a manifest are marked deprecated, never hard-deleted while referenced.

## Consequences
- + New modules self-register; the platform stays untouched.
- − Manifest changes need care (deprecation instead of deletion).
