# Architecture Decision Records

Format: `NNNN-title.md` with **Status** (Proposed, Accepted, Superseded by NNNN), **Context**, **Decision**, **Consequences**, and **Revisit when** if deferred.
Never rewrite an accepted ADR's decision: supersede it with a new one.

| ADR | Title | Status |
|---|---|---|
| [0001](0001-modular-monolith.md) | Modular monolith per product | Accepted |
| [0002](0002-authentication-authorization.md) | Keycloak, local JWT validation, permission cache | Accepted |
| [0003](0003-multitenancy.md) | Shared metadata + schema per tenant for business data | Accepted |
| [0004](0004-cqrs-mediator-result.md) | CQRS with Mediator (source-generated) and Result pattern | Accepted |
| [0005](0005-outbox-no-broker.md) | Postgres outbox, no message broker | Accepted |
| [0006](0006-error-handling.md) | RFC 9457, error codes, error log | Accepted |
| [0007](0007-logging-tracing.md) | Structured logs and basic tracing without observability stack | Accepted |
| [0008](0008-i18n-time-currency.md) | Language, time zones, currency and exchange rates | Accepted |
| [0009](0009-repository-packaging-stages.md) | Repository and packaging stages (A → B) | Accepted (Stage A active) |
| [0010](0010-audit-trail.md) | Opt-in audit trail with old/new values | Accepted |
| [0011](0011-module-manifest.md) | Module manifest for permissions and menus | Accepted |
| [0012](0012-context-engineering.md) | Context engineering and serial agent orchestration | Accepted |
| [0013](0013-module-schema-migrations.md) | Platform module schemas migrated by the host at startup | Accepted |
| [0014](0014-verifiable-security.md) | Verifiable security level | Accepted |
| [0015](0015-user-management.md) | Users live in Keycloak, least-privilege management, invitation by email | Accepted |
