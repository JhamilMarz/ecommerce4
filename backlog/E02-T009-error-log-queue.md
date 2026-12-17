---
id: E02-T009
title: Error log queue
epic: E02
model: opus
commit: feat(web)
depends_on: [E02-T004, E02-T005]
---
## Goal
Build the asynchronous part of the error log: a bounded queue and a background writer that stores entries in batches. Requests never wait for the log, and a storage failure never affects them.
## Context (read only these)
- docs/errors.md (Error log)
- docs/adr/0006-error-handling.md
- docs/conventions.md (Time, Logging, Testing)
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
- Directory.Packages.props
## Notes
- Use `System.Threading.Channels` and a `BackgroundService`. The storage is an internal interface; tests use a fake and E02-T010 adds PostgreSQL.
- `BoundedChannelFullMode.DropWrite` makes `TryWrite` return `true` for a dropped item; use the `itemDropped` callback or another mode to detect drops.
- For time-based tests use `Microsoft.Extensions.TimeProvider.Testing`, 10.x.
## Acceptance criteria
- [ ] The public API to record an error is synchronous, never blocks and never throws; background jobs can also use it, without an HTTP request
- [ ] An entry has every column of docs/errors.md; `tenant_id`, `user_id`, `method` and `path` are optional
- [ ] `occurred_at` comes from `TimeProvider`, and `id` is a version 7 UUID
- [ ] `path` has no query string; message and stack trace are cut at a maximum length
- [ ] The writer stores a batch when it is full or when the flush interval passes; capacity, batch size and interval come from options validated at startup
- [ ] With a full queue the new entry is dropped, and a `Warning` with the number of dropped entries is logged at most once per flush interval
- [ ] A storage failure logs a `Warning`, drops that batch and the writer continues with the next one; it is never recorded in the error log itself
- [ ] On shutdown the pending entries are stored, within the shutdown timeout of the host
- [ ] Tests cover each criterion without real delays
## Verification
dotnet test tests/Platform.Web.Tests --filter "FullyQualifiedName~ErrorLog"
## Out of scope
- PostgreSQL storage and the call from the exception handler (E02-T010)
- Values for `tenant_id` and `user_id` (E03)
