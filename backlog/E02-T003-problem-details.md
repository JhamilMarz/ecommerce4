---
id: E02-T003
title: Platform.Web and Problem Details
epic: E02
model: opus
commit: feat(web)
depends_on: [E02-T001]
---
## Goal
Create the `Platform.Web` building block and map a failed `Result` to an RFC 9457 response. Every endpoint of the platform and of the products then returns errors in one format.
## Context (read only these)
- docs/errors.md (Response format, Error types, Code naming)
- docs/adr/0006-error-handling.md
- docs/conventions.md (General, Testing)
- src/BuildingBlocks/Platform.SharedKernel/**
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- Platform.slnx, Directory.Packages.props
## Notes
- `Platform.Web` is a class library with a `FrameworkReference` to `Microsoft.AspNetCore.App`. Use `AddProblemDetails()`; do not write a serializer.
- Hosts use two entry points, one for services and one for the request pipeline. Later tasks of this epic add to them, so that a host never changes for a new cross-cutting feature.
- `type` is `https://errors.platform.local/<module>/<error>` in lowercase kebab-case: `TENANT.KEY_TAKEN` gives `tenant/key-taken`.
## Acceptance criteria
- [ ] One extension method turns a failed `Result` or `Result<T>` into a response with status by `ErrorType`, as in the table of docs/errors.md; a test covers each type
- [ ] The response has content type `application/problem+json` and `type`, `title`, `status`, `instance`, `code` and `traceId`
- [ ] `traceId` is the W3C id of the current activity (`00-<trace>-<span>-<flags>`) and is never empty
- [ ] `errors` is present only for a `ValidationError`
- [ ] The services entry point registers `TimeProvider.System` without replacing a `TimeProvider` that is already registered
- [ ] `Platform.Host` uses both entry points
- [ ] `tests/Platform.Web.Tests` exists, is in `Platform.slnx` and tests through an in-memory server
## Verification
dotnet test tests/Platform.Web.Tests
## Out of scope
- Exceptions, unknown routes and invalid requests (E02-T004)
- 401 and 403 from authentication (E03)
