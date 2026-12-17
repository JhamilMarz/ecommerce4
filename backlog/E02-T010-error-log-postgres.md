---
id: E02-T010
title: Error log in PostgreSQL
epic: E02
model: opus
commit: feat(web)
depends_on: [E02-T008, E02-T009]
---
## Goal
Store the error log in the `ops` database and record every unexpected error. Support can then find an error by the code that the user reports.

The table is created by the service at startup with idempotent SQL. The Docker init scripts run only on an empty volume, every service writes to this table, and the Diagnostics module does not exist until E10.
## Context (read only these)
- docs/errors.md (Response format, Error log)
- docs/adr/0006-error-handling.md
- docs/conventions.md (Naming, Persistence, Logging, Testing)
- deploy/.env.example
- deploy/postgres/init/01-databases.sql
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
- Directory.Packages.props
- docs/errors.md (Error log)
- README.md
## Notes
- Plain `Npgsql` 10.x, without EF Core: one table and one insert. Keep `Include Error Detail` off, because details can contain personal data.
- Connection string name: `Ops`. No password in the repository; README explains how to set it for local development.
- The response shows the full W3C id, while logs have only its 32-character trace id. Store the 32-character part, which is the same in all services, and say so in docs/errors.md.
## Acceptance criteria
- [ ] The schema `diagnostics` and the table `error_log` have the columns of docs/errors.md in snake_case, `timestamptz` for time, and indexes on `trace_id` and `occurred_at`
- [ ] Creation is idempotent and takes a PostgreSQL advisory lock; a test runs it several times in parallel without errors
- [ ] A batch is stored with one round trip and parameters only
- [ ] The exception handler records every unhandled exception with service, method, path, exception type, message and stack trace
- [ ] 4xx responses and requests aborted by the client create no row
- [ ] Integration test: a request that throws gives a 500 and one row whose `trace_id` is contained in the `traceId` of the response
- [ ] With `ops` down or without the connection string, the service starts and answers requests and logs a `Warning`; when the database returns, the table is created and later errors are stored without a restart
- [ ] Tests use `Platform.Testing`, not the development stack
## Verification
dotnet test tests/Platform.Web.Tests && dotnet test tests/Platform.Host.Tests
## Out of scope
- Query endpoint and 30-day purge (E10)
- Values for `tenant_id` and `user_id` (E03)
