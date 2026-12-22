---
id: C-009
title: Test and document exceptions after the response started
epic: changes
model: sonnet
commit: test(web)
depends_on: [E03-T011]
---
## Goal
An exception thrown after the response has started skips the platform exception handler, and the framework logs it itself, possibly more than once. No test covers this case (found in E02-T004). Pin the behavior with a test and state it in the docs, so nobody expects a Problem Details body there.
## Context (read only these)
- src/BuildingBlocks/Platform.Web/Problems/GlobalExceptionHandler.cs
- tests/Platform.Web.Tests/ExceptionHandlingTests.cs
- docs/errors.md (unexpected errors)
## Allowed paths
- tests/Platform.Web.Tests/ExceptionHandlingTests.cs
- src/BuildingBlocks/Platform.Web/Problems/GlobalExceptionHandler.cs
- docs/errors.md
## Acceptance criteria
- [ ] A test with an endpoint that writes part of the body and then throws shows: the status stays the one already sent, the body is not replaced by Problem Details, and the exception is not lost from the logs
- [ ] The test states how many times the exception is logged today; if the exception is logged twice, the handler or the pipeline avoids it, or the result explains why not
- [ ] docs/errors.md says that after the response started there is no Problem Details body
## Verification
dotnet test tests/Platform.Web.Tests --filter "FullyQualifiedName~ExceptionHandling"
## Out of scope
- Buffering responses so the handler can still answer
