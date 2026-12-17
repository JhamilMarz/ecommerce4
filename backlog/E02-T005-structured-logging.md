---
id: E02-T005
title: Structured logging
epic: E02
model: sonnet
commit: feat(web)
depends_on: [E02-T003]
---
## Goal
Configure JSON logs with correlation data, so that a support code leads to the log lines of its request without an observability stack.
## Context (read only these)
- docs/adr/0007-logging-tracing.md
- docs/conventions.md (Logging, Testing)
- src/BuildingBlocks/Platform.Web/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- Directory.Packages.props
## Notes
- Built-in console JSON formatter only; no Serilog. Hosting already offers activity tracking for `TraceId` and `SpanId`.
- The service name is the host's application name unless configuration overrides it. E02-T010 stores the same value, so expose it in one place.
- Measure time with `TimeProvider`, so that the test does not wait.
## Acceptance criteria
- [ ] Console logs are one JSON object per line, with scopes and UTC timestamps
- [ ] Every line logged during a request has `TraceId` (32 hex characters), `SpanId` and `Service`
- [ ] Background services can open the same `Service` scope through one shared helper
- [ ] A request that takes more than 1 s logs one `Warning` with method, route template, status and elapsed milliseconds; the threshold comes from options
- [ ] The slow request log has no query string and no concrete path, because they can contain personal data
- [ ] A normal request writes no `Information` line, framework categories included
- [ ] A test proves that an outgoing `HttpClient` call made during a request sends `traceparent` with the same trace id
## Verification
dotnet test tests/Platform.Web.Tests
## Out of scope
- `TenantId` and `UserId` scopes (E03)
- Docker log rotation (E11)
- OpenTelemetry (deferred, see docs/roadmap.md)
