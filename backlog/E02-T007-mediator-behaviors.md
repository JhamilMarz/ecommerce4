---
id: E02-T007
title: Mediator and pipeline behaviors
epic: E02
model: opus
commit: feat(web)
depends_on: [E02-T005, E02-T006]
---
## Goal
Add `Mediator` with the validation and failure logging behaviors, so that the handlers of E04 receive valid input and their failures are logged in one place.

`Mediator` 3.0.2 generates code in the host that names every message and handler. With internal handlers in another assembly, that code does not compile (`CS0122`). A trial showed that it compiles and runs when the module grants `InternalsVisibleTo` to the host. Document that rule and guard it with an architecture test, because it also lets host code reach module internals.
## Context (read only these)
- docs/adr/0004-cqrs-mediator-result.md
- docs/conventions.md (CQRS and results, Logging, Testing)
- docs/errors.md (Generic codes)
- src/BuildingBlocks/Platform.SharedKernel/**
- src/BuildingBlocks/Platform.Web/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
- tests/Platform.Architecture.Tests/**
- .claude/skills/new-module/SKILL.md
## Allowed paths
- src/BuildingBlocks/Platform.SharedKernel/**
- src/BuildingBlocks/Platform.Web/**
- src/Host/Platform.Host/**
- tests/Platform.Web.Tests/**
- tests/Platform.Host.Tests/**
- tests/Platform.Architecture.Tests/**
- Directory.Packages.props
- docs/adr/0004-cqrs-mediator-result.md
- .claude/skills/new-module/SKILL.md
## Notes
- `Platform.Web` references `Mediator.Abstractions`. `Mediator.SourceGenerator` goes only in the outermost project: `Platform.Host`, and `Platform.Web.Tests` for its own fixtures.
- Use stable 3.0.x versions of `Mediator` and `FluentValidation` 12.x (Apache-2.0).
- If the generator cannot run in `Platform.Host` while no messages exist, leave that registration to E04 and report it. Do not add a dummy message to the host.
- The host's `Program` is in the global namespace, so the new rule must select host types by assembly and exclude the generated code of `Mediator`.
## Acceptance criteria
- [ ] The validation behavior runs every FluentValidation validator of the message; on failure it returns a `ValidationError` and the handler does not run
- [ ] It works for `Result` and `Result<T>` without reflection, and does nothing when the message has no validator
- [ ] Field names in `errors` are camelCase, also in nested paths (`address.street`)
- [ ] Built-in validators map to `VALIDATION.*` codes: not empty or null -> `VALIDATION.REQUIRED`, maximum length -> `VALIDATION.MAX_LENGTH`, email or regular expression -> `VALIDATION.INVALID_FORMAT`, comparisons and ranges -> `VALIDATION.OUT_OF_RANGE`, any other -> `VALIDATION.INVALID`; an explicit code with a dot is kept
- [ ] The logging behavior logs a failed `Result` at `Information` with message type name, error code and elapsed time, never the message content or the description; a success logs nothing
- [ ] An exception passes through both behaviors unchanged
- [ ] Architecture rule: host code uses only the `<X>Module` entry point of a module; it has a green test on the real assemblies and a test that detects a violating fixture
- [ ] ADR-0004 describes the `InternalsVisibleTo` rule and its reason, without changing the decision; the `new-module` skill adds it to the module project and stays within 60 lines
## Verification
dotnet test tests/Platform.Web.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Real commands and the golden slice (E04)
- Transaction behavior: ADR-0004 leaves it to `SaveChanges` in the handler
