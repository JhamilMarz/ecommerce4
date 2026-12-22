---
id: C-018
title: Exception logging after the response started and inner exceptions
epic: changes
model: sonnet
commit: fix(web)
depends_on: [E04-T013]
---
## Goal
Close the gaps of exception handling. After the response started, the framework logs the exception with its full message (it can carry personal data), maybe twice on a real Kestrel host, and no error log entry is stored. The log of `GlobalExceptionHandler` also drops inner exceptions, and its 500 body repeats the code of `UnexpectedProblem`.
## Context (read only these)
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Web/PlatformWebExtensions.cs
- src/BuildingBlocks/Platform.Web/Problems/**
- tests/Platform.Web.Tests/ExceptionHandlingTests.cs
- docs/errors.md
## Allowed paths
- src/BuildingBlocks/Platform.Web/**
- tests/Platform.Web.Tests/**
- docs/errors.md
## Acceptance criteria
- [ ] An exception thrown after the response started produces no log record with its message, checked in a test on a real Kestrel host
- [ ] That exception is stored in the error log once, with trace id and route data as for other unexpected errors
- [ ] The log of an unhandled exception also has the types of its inner exceptions, never a message
- [ ] The 500 body of the handler and of `UnexpectedProblem.WriteAsync` is built in one place
- [ ] docs/errors.md matches; the `CLAUDE.md` of the block stays within 40 lines
## Verification
dotnet test tests/Platform.Web.Tests
## Out of scope
- Request logging (C-019)
