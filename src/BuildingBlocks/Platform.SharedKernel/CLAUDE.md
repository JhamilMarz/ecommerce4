# Platform.SharedKernel

Dependency-free types every module uses: results, errors, money. Rules: [docs/errors.md](../../../docs/errors.md), [ADR-0004](../../../docs/adr/0004-cqrs-mediator-result.md), [ADR-0006](../../../docs/adr/0006-error-handling.md), [ADR-0008](../../../docs/adr/0008-i18n-time-currency.md).

## Public API
Namespaces: `Platform.SharedKernel`, `Platform.SharedKernel.Results`.

- `Result` / `Result<T>`: `Success()`, `Success(value)`, `Failure(error)`, `Failure<T>(error)`; `IsSuccess`, `IsFailure`, `Error`, `Value` (throws on failure). Implicit from `T` and from `Error`.
- `Error` (record): factories `Validation`, `Unauthorized`, `Forbidden`, `NotFound`, `Conflict`, `BusinessRule`; properties `Code`, `Description`, `Type`.
- `ErrorType`, `ValidationError(errors)` (field → codes), `GeneralErrorCodes`, `ValidationErrorCodes`, `IFailureFactory<TSelf>`.
- `Locales.IsSupported(locale)` (`es`, `en`), `TimeZones.IsValidId(id)` (IANA id), `TimeZones.MaxLength`.
- `Money` (record struct): `new Money(10.5m, "USD")`; `+ - *`, `Add`, `Subtract`, `Multiply`, comparisons, `Round(decimals)`.

```csharp
Result<Guid> Create(string key) =>
    key == "taken" ? Error.Conflict("TENANT.KEY_TAKEN", "Tenant key already in use") : Guid.NewGuid();

var result = Result.Failure<Guid>(Error.NotFound("TENANT.NOT_FOUND", "Tenant not found"));
if (result.IsFailure) { var code = result.Error.Code; }

var total = new Money(10.50m, "USD") * 2 + new Money(1m, "USD"); // mixing currencies throws
```

## Not here
- Module error codes: define them in the module's `Domain/` (e.g. `TenantsErrors`).
- Exceptions for expected failures: return `Result`.
- Infrastructure, HTTP, JSON. Problem Details live in `Platform.Web`.
- Clock: `TimeProvider` is registered by `Platform.Web`; use it, never `DateTime.UtcNow`.
- Not built yet (later epics): entity base, domain events.

## Test
`dotnet test tests/Platform.SharedKernel.Tests` (no Docker needed).
