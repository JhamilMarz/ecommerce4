---
id: C-008
title: Request logs: early Service scope and personal data in exception messages
epic: changes
model: sonnet
commit: fix(web)
depends_on: [E03-T011]
---
## Goal
Two defects of the request logs found in E02-T005. The `Service` log scope starts inside `UsePlatformWeb`, so logs of earlier middleware lack it. Exception messages are logged as they are and may contain personal data, against docs/conventions.md (Logging). Fix both. The reviewer accepted the `PathFreeLoggerFactory` approach, so keep it.
## Context (read only these)
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Web/PlatformWebExtensions.cs
- src/BuildingBlocks/Platform.Web/Logging/RequestLoggingMiddleware.cs
- src/BuildingBlocks/Platform.Web/Problems/GlobalExceptionHandler.cs
- docs/conventions.md (Logging)
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
## Acceptance criteria
- [ ] A log written by the first middleware of `UsePlatformWeb` carries the `Service` scope; a test shows it
- [ ] Logs of unhandled exceptions carry the exception type and the stack, never the exception message; a test with a marker message shows it is not logged
- [ ] The error log still stores what docs/errors.md says; its tests pass unchanged
- [ ] The Platform.Web `CLAUDE.md` states both rules and stays within 40 lines
## Verification
dotnet test tests/Platform.Web.Tests
## Out of scope
- Replacing `PathFreeLoggerFactory`
- Tenant and user ids on the slow-request warning
