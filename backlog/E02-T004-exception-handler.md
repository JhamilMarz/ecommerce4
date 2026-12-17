---
id: E02-T004
title: Global exception handler
epic: E02
model: sonnet
commit: feat(web)
depends_on: [E02-T003]
---
## Goal
Make every error that does not come from a `Result` use the same Problem Details format: unhandled exceptions, unknown routes and requests the framework rejects. Clients can then rely on `code` and `traceId` in all cases.
## Context (read only these)
- docs/errors.md (Response format, Generic codes)
- docs/adr/0006-error-handling.md
- docs/conventions.md (Logging, Testing)
- src/BuildingBlocks/Platform.SharedKernel/**
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/HostStartupTests.cs
## Allowed paths
- src/BuildingBlocks/Platform.SharedKernel/**
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- docs/errors.md (Generic codes)
## Notes
- Use `IExceptionHandler` and status code pages.
- Minimal APIs answer invalid JSON with an empty 400 in Production but throw `BadHttpRequestException` in Development. Both must give the same response.
- Since .NET 10 the middleware does not log exceptions that an `IExceptionHandler` handled, so the handler must log them.
## Acceptance criteria
- [ ] An unhandled exception gives 500 `GENERAL.UNEXPECTED`; the body has no exception message, type or stack trace in any environment
- [ ] The exception is logged exactly once, at `Error`, through `[LoggerMessage]`
- [ ] An unknown route gives 404 `GENERAL.NOT_FOUND`
- [ ] A wrong method gives 405 `GENERAL.METHOD_NOT_ALLOWED` and a wrong content type gives 415 `GENERAL.UNSUPPORTED_MEDIA_TYPE`; both codes are new in SharedKernel and in docs/errors.md
- [ ] Invalid JSON gives 400 `GENERAL.VALIDATION` without `errors`, in Development and in Production
- [ ] Other empty 4xx and 5xx responses use the generic code of their status; a 4xx without one uses `GENERAL.VALIDATION` and keeps its status
- [ ] A request aborted by the client is not logged as an error
- [ ] A response that an endpoint already wrote as Problem Details is not changed
## Verification
dotnet test tests/Platform.Web.Tests
## Out of scope
- Storing the error in `error_log` (E02-T010)
- The rate limiter that returns 429 (not in E02)
