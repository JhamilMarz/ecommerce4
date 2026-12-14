# 0010 — Opt-in audit trail with old/new values

**Status:** Accepted (2026-12-14)

## Context
Old and new values are required, but storage is limited. Audit is only for sensitive processes. Pilot: `Product` entity of the sample Products service.

## Decision
- **Opt-in**: only entities implementing `IAudited` are audited; fields with `[AuditIgnore]` are excluded (secrets, large blobs).
- An EF Core `SaveChangesInterceptor` (in `Platform.Persistence`) writes `audit_log` rows **in the same transaction** as the change.
- Columns: `id, occurred_at, tenant_id, user_id, trace_id, entity_type, entity_id, action (insert|update|delete), changes jsonb` where `changes = { "field": { "old": …, "new": … } }` (only changed fields on update).
- Location: same database/schema as the audited entity (tenant schema for products, module schema for platform) so the transaction stays local.
- Initial audited entities: `Product` (pilot). Recommended next: tenant roles, role permissions, user-role assignments, tenant status.
- No automatic purge (legal retention to be defined); partition by month if volume grows.

## Consequences
- + Audit cannot be lost or diverge from data.
- − Extra write per audited change; kept small by opt-in and changed-fields-only.
