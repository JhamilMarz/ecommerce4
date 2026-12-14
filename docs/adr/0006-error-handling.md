# 0006 — RFC 9457, error codes, error log

**Status:** Accepted (2026-12-14)

## Context
Users need a way to request support for an error; developers need to find it. No observability stack yet.

## Decision
- All error responses use **RFC 9457 Problem Details** (`AddProblemDetails()` + `IExceptionHandler`, built into ASP.NET Core).
- Extensions: `code` (stable `<MODULE>.<ERROR>`), `traceId` (W3C, shown to users as support code), `errors` (validation).
- `Result` errors map to status by `ErrorType`; unhandled exceptions → 500 `GENERAL.UNEXPECTED`.
- Unexpected errors (5xx, failed jobs) stored in `ops` DB table `diagnostics.error_log`, written asynchronously in batches via a bounded channel (drop + stdout warning when full). 4xx not stored.
- Retention **30 days**, daily purge (Diagnostics module). Superadmin queries by `traceId`; tenant admins see own tenant without stack trace.
- Details: [docs/errors.md](../errors.md).

## Consequences
- + Industry-standard format; clients translate by `code`.
- + Support by code without any extra service.
- − `ops` DB is a shared sink across services (accepted: it is diagnostics, not business data).

## Revisit when
Observability stack arrives (Phase 2): error_log may be replaced by the log/trace backend.
