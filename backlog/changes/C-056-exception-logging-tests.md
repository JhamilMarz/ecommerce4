---
id: C-056
title: Test exclusions after response start and document the limit
epic: changes
model: sonnet
commit: test(web)
depends_on: [C-048]
---
## Goal
`docs/errors.md` states that a client abort and a 4xx `BadHttpRequestException` after the response started are not recorded, pinned by `ExceptionHandlingTests`, but no test covers them. It also does not say that only 10 inner exception types are logged.
## Context (read only these)
- docs/errors.md
- src/BuildingBlocks/Platform.Web/Problems/StartedResponseExceptionMiddleware.cs
- src/BuildingBlocks/Platform.Web/Problems/UnexpectedErrorReport.cs
- tests/Platform.Web.Tests/ExceptionHandlingTests.cs
## Allowed paths
- tests/Platform.Web.Tests/**
- docs/errors.md
## Acceptance criteria
- [ ] One test per exclusion after the response started: nothing is recorded
- [ ] `docs/errors.md` states the limit of 10 inner exception types
## Verification
dotnet test tests/Platform.Web.Tests --filter "FullyQualifiedName~ExceptionHandling"
## Out of scope
- Code changes; a failing exclusion is a `blocker`
