# Conventions

Rules every agent and human follows. Rules that can be checked by tools are enforced by the build (analyzers, `dotnet format`, architecture tests) — do not rely on memory.

## General
- .NET 10, C# latest, `Nullable` enabled, `TreatWarningsAsErrors`, central package management (`Directory.Packages.props`).
- Code, comments, docs, commits: English.
- Prefer the BCL and source generators. A new NuGet dependency needs a reason in the task or an ADR. Never add commercial-license packages (MediatR ≥13, AutoMapper ≥15, MassTransit ≥9, Duende).
- `internal` by default. Public surface of a module = module entry point + `.Contracts` project.

## Naming
| Item | Convention | Example |
|---|---|---|
| Module project | `Platform.Modules.<Module>` | `Platform.Modules.Tenants` |
| Feature folder | `Features/<VerbNoun>` | `Features/CreateTenant` |
| Command / query | `<VerbNoun>Command` / `Get<Noun>Query` | `CreateTenantCommand`, `GetTenantQuery` |
| Endpoint route | `/api/<module>/<resource>` kebab-case, plural | `/api/tenants`, `/api/access/roles` |
| DB schema / table / column | snake_case | `access.role_permissions` |
| Permission | `<module>.<resource>.<action>` | `products.items.read` |
| Error code | `<MODULE>.<ERROR>` upper snake | `TENANT.NOT_FOUND` |
| Integration event | past tense, in `.Contracts` | `TenantCreated` |

## Vertical slice anatomy
One folder per feature containing:
- `<Feature>Endpoint.cs` — Minimal API mapping, `.RequirePermission(...)`, maps `Result` to HTTP.
- `<Feature>.cs` — command/query record, handler, FluentValidation validator, response DTO.

Copy the **golden slice** named in the module `CLAUDE.md`; do not invent new structures.

## CQRS and results
- `Mediator` (martinothamar) source generator. Handlers return `ValueTask<Result<T>>`.
- Expected failures (validation, not found, conflict, forbidden) → `Result.Failure(Error)`. **Never throw for expected failures.**
- Exceptions only for bugs and infrastructure failures; the global handler turns them into 500 + `error_log`.
- Each module defines its errors in `Domain/<Module>Errors.cs` (see [errors.md](errors.md)).

## Persistence
- EF Core + Npgsql. Reads: `AsNoTracking`, project to DTOs in the query. Dapper only with a justified hot path.
- Migrations per DbContext; never edit an applied migration. Tenant schema migrations must be idempotent and expand/contract compatible (N and N+1 coexist during rollout).
- Money: `numeric(19,4)`; exchange rates: `numeric(19,8)`; timestamps: `timestamptz` (UTC).
- Entities needing audit implement `IAudited`; sensitive fields get `[AuditIgnore]`.

## Time, money, language
- Use `TimeProvider` (injected), never `DateTime.Now`/`UtcNow`. Store and return UTC ISO 8601. `DateOnly` for dates without time.
- Use `Money(Amount, Currency)` from SharedKernel; never `double`/`float` for money. Rounding `MidpointRounding.AwayFromZero`.
- The API returns error **codes** and invariant data; the client translates and formats. Server-side text (emails, reports) uses `.resx` + `IStringLocalizer`.

## Logging
- `ILogger<T>` with source-generated `[LoggerMessage]` methods. Message templates, no string interpolation.
- Never log secrets, tokens, passwords, or personal data (names, emails, documents). Log ids.
- Levels: `Information` for business events, `Warning` for handled anomalies, `Error` for failures. No per-request info logs.

## Testing
- xUnit v3, Testcontainers PostgreSQL, fake JWT issuer from `Platform.Testing`. Real Keycloak only in a few end-to-end tests tagged `Category=E2E`.
- Each slice: handler tests (happy path + every error code) and one endpoint integration test.
- Architecture tests (ArchUnitNET) guard module boundaries.
- Coverage: ≥ 80% `src/`, ≥ 70% `samples/`. Enforced by the gate.
- Test names: `Method_State_Expected` or `Should_<behavior>_When_<condition>`.

## Git
- Single branch `main` (serial agents). One task = one commit.
- Conventional Commits with task id: `feat(tenants): create tenant [E04-T002]`.
- Never commit `.env`, secrets, or generated coverage files.

## Definition of Done (a task)
1. Acceptance criteria met.
2. Gate green: `dotnet build` (no warnings), `dotnet format --verify-no-changes`, `dotnet test`, coverage threshold.
3. New error codes, permissions, or endpoints documented where the task says.
4. No changes outside the files/modules the task allows.
