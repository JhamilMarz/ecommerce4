---
id: E02-T002
title: Money
epic: E02
model: sonnet
commit: feat(shared-kernel)
depends_on: [E02-T001]
---
## Goal
Add the `Money` value object, so amounts always travel with their currency and are never computed with floating point.
## Context (read only these)
- docs/adr/0008-i18n-time-currency.md (Currency)
- docs/conventions.md (Time, money, language; Testing)
- src/BuildingBlocks/Platform.SharedKernel/**
- tests/Platform.SharedKernel.Tests/Platform.SharedKernel.Tests.csproj
## Allowed paths
- src/BuildingBlocks/Platform.SharedKernel/**
- tests/Platform.SharedKernel.Tests/**
## Notes
- An invalid currency or an operation between two currencies is a bug of the caller, so it throws. User input is validated before a `Money` is created.
- `Money` checks only the format of the currency. The ISO 4217 catalog belongs to the Currencies module.
## Acceptance criteria
- [ ] `Money(decimal Amount, string Currency)` is immutable and compares by value
- [ ] The currency must be three uppercase ASCII letters; anything else, including a default instance being used, throws
- [ ] Addition, subtraction and comparison work for the same currency and throw `InvalidOperationException` for different ones
- [ ] Multiplication by a `decimal` keeps the currency
- [ ] Rounding to a given number of decimals uses `MidpointRounding.AwayFromZero`, tested with positive and negative midpoints
- [ ] Amounts are never rounded implicitly
- [ ] The text form uses the invariant culture, proven by a test that runs under a culture with a decimal comma
- [ ] No `double` or `float` in the public API
## Verification
dotnet test tests/Platform.SharedKernel.Tests --filter "FullyQualifiedName~Money"
## Out of scope
- ISO 4217 catalog, decimals per currency and exchange rates (E07)
- EF Core mapping of `Money` (E09)
