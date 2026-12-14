# 0007 — Structured logs and basic tracing without observability stack

**Status:** Accepted (2026-12-14)

## Context
Clean structured logs and basic traceability are required now; observability services only after production.

## Decision
- Built-in `Microsoft.Extensions.Logging` with the **JSON console formatter** (no Serilog, no sinks). Source-generated `[LoggerMessage]`.
- Logging scopes add `TraceId`, `SpanId`, `TenantId`, `UserId`, `Service`.
- W3C `traceparent` propagated on outgoing `HttpClient` calls (built into .NET `Activity`). `traceId` returned in every error (ADR-0006).
- No per-request information logs; only failures, slow requests (> 1 s, warning) and business events.
- Docker `json-file` log driver with rotation (`max-size: 10m`, `max-file: 3`).
- No PII or secrets in logs.

## Consequences
- + Zero extra containers; logs greppable by `traceId` across services.
- − No dashboards or distributed trace UI until Phase 2.

## Revisit when
Production go-live → add OpenTelemetry exporter + collector + backend.
