# 0005 — Postgres outbox, no message broker

**Status:** Accepted (2026-12-14)

## Context
No RabbitMQ/Redis at start. Modules must stay decoupled so they can become services later.

## Decision
- Domain/integration events are written to an `outbox` table **in the same transaction** as the change.
- A `BackgroundService` (with `PeriodicTimer`) dispatches pending rows using `SELECT … FOR UPDATE SKIP LOCKED` → safe with multiple instances. Handlers are idempotent (processed-message table per consumer).
- Publishing/consuming through an `IEventBus` abstraction; in-process transport now.
- Cross-service needs in MVP are avoided: tenant schemas are provisioned lazily (ADR-0003) and permissions use caches (ADR-0002). If a product needs platform events, platform exposes an internal event feed (`GET /internal/events?after=<cursor>`) polled by the product.
- Background jobs: `BackgroundService` + `PeriodicTimer`; no Hangfire/Quartz.

## Consequences
- + No extra container; reliable at-least-once delivery.
- − Polling latency (seconds). Acceptable.

## Revisit when
Fan-out or event volume exceeds what polling handles → RabbitMQ transport behind `IEventBus`.
