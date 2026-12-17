---
id: E02-T011
title: Health checks
epic: E02
model: sonnet
commit: feat(web)
depends_on: [E02-T010]
---
## Goal
Expose liveness and readiness endpoints, so that Docker and the reverse proxy can tell a dead process from one that waits for its database.
## Context (read only these)
- docs/architecture.md (Containers, Cross-cutting)
- docs/conventions.md (Logging, Testing)
- src/BuildingBlocks/Platform.Web/**
- src/BuildingBlocks/Platform.Testing/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- README.md (Getting started)
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- README.md
## Notes
- Use the built-in health checks and a small check with `Npgsql`; no third-party health check package.
- Each host says which database it requires: `Platform.Host` uses the connection string `Platform`, a product uses its own. The check of `Ops` comes with `Platform.Web`.
## Acceptance criteria
- [ ] `GET /health/live` gives 200 while the process runs and checks no dependency
- [ ] `GET /health/ready` gives 200 `Healthy` when the required database and `ops` answer
- [ ] With the required database down or its connection string missing, ready gives 503 `Unhealthy`
- [ ] With only `ops` down, ready gives 200 `Degraded`: the error log must not take the service out
- [ ] Each database check has a timeout of at most 3 s
- [ ] The body has only the overall status; no host names, connection data or exception messages
- [ ] Both endpoints are anonymous and send no-cache headers
- [ ] README shows how to set the `Platform` connection string for local development
## Verification
dotnet test tests/Platform.Web.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Keycloak check: tokens are validated locally (E03)
- Container health checks of the services in compose (E11)
