---
id: E02-T001
title: Result and Error
epic: E02
model: opus
commit: feat(shared-kernel)
depends_on: []
---
## Goal
Create the `Result` and `Error` types that every handler returns, with the generic error codes. Expected failures become values instead of exceptions, and the HTTP mapping and the validation behavior of later tasks depend on this API.
## Context (read only these)
- docs/errors.md (Error types, Code naming, Generic codes)
- docs/adr/0004-cqrs-mediator-result.md
- docs/conventions.md (CQRS and results, Testing)
- tests/Directory.Build.props
- tests/Platform.Host.Tests/Platform.Host.Tests.csproj
## Allowed paths
- src/BuildingBlocks/Platform.SharedKernel/**
- tests/Platform.SharedKernel.Tests/**
- Platform.slnx
- docs/errors.md (Generic codes)
## Notes
- Building block types used by modules are public; everything else is internal.
- The validation behavior (E02-T007) must create a failed `Result` or `Result<T>` from a generic `TResponse` without reflection, for example through an interface with a static abstract method. Include that here.
- Keep the types small (ADR-0004 expects about 50 lines for `Result`). No functional helpers such as `Map` or `Bind` until a task needs them.
## Acceptance criteria
- [ ] `Error` is immutable, has code, description and `ErrorType`, and one factory per expected type: Validation, Unauthorized, Forbidden, NotFound, Conflict, BusinessRule
- [ ] `ErrorType` has the seven values of docs/errors.md, including Unexpected
- [ ] `ValidationError` is an `Error` with code `GENERAL.VALIDATION`, type Validation and a field -> list of codes dictionary
- [ ] `Result` and `Result<T>` expose success or failure; reading the value of a failure or the error of a success throws `InvalidOperationException`
- [ ] A value and an `Error` convert implicitly to `Result<T>`, and an `Error` to `Result`
- [ ] Generic code can create a failure of `Result` and `Result<T>` without reflection, proven by a test
- [ ] Every `GENERAL.*` code of docs/errors.md and the codes `VALIDATION.REQUIRED`, `VALIDATION.MAX_LENGTH`, `VALIDATION.INVALID_FORMAT`, `VALIDATION.OUT_OF_RANGE`, `VALIDATION.INVALID` (fallback) are defined once; docs/errors.md lists the same codes
- [ ] `tests/Platform.SharedKernel.Tests` exists, is in `Platform.slnx` and covers the criteria above
## Verification
dotnet test tests/Platform.SharedKernel.Tests
## Out of scope
- Mapping to HTTP (E02-T003)
- `Money` (E02-T002)
- Entity base class and domain events (E04, E08)
