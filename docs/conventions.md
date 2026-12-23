# Conventions

Rules every agent and human follows. Rules that can be checked by tools are enforced by the build (analyzers, `dotnet format`, architecture tests) — do not rely on memory.

## General
- .NET 10, C# latest, `Nullable` enabled, `TreatWarningsAsErrors`, central package management (`Directory.Packages.props`).
- Code, comments, docs, commits: English.
- Prefer the BCL and source generators. A new NuGet dependency needs a reason in the task or an ADR. Never add commercial-license packages (MediatR ≥13, AutoMapper ≥15, MassTransit ≥9, Duende).
- `internal` by default. Public surface of a module = module entry point + `.Contracts` project.
- Every building block has a `CLAUDE.md` of at most 40 lines: purpose, public API with a short usage example, what does not belong there, test command. Link to docs instead of repeating rules.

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
| Private field (also `static readonly`) | `_camelCase`, required by the build (IDE1006) | `_success` |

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
- Pipeline behaviors constrain `TResponse : IFailureFactory<TResponse>`, so they build a failed `Result` or `Result<T>` without reflection.
- Endpoints return `result.ToProblem()`, never their own `TypedResults.Problem` (`instance` and `traceId` would be missing). The host gets exception handling from `UsePlatformWeb`; its own `IExceptionHandler` never runs.

## Input and external calls
- Free text stored in PostgreSQL rejects control characters in the validator (`VALIDATION.INVALID_FORMAT`) and in the domain (`Tenant.HasNoControlCharacters`); U+0000 otherwise ends in 500.
- An operation of several Keycloak calls: from the first step that must not stay half done, use `CancellationToken.None`, undo it on any failure (also a timeout: Keycloak may have executed the call), and log an `Error` with ids only when the undo fails. Example: `KeycloakTenantUsers.JoinAsync`.

## Persistence
- EF Core + Npgsql. Reads: `AsNoTracking`, project to DTOs in the query. Dapper only with a justified hot path.
- List endpoints are always paged: `page`/`pageSize` query parameters, `this.AddPageRequestRules()` in the validator, `ToPageAsync` on a query with a total order; response `Page<T>`.
- Migrations per DbContext; never edit an applied migration. Tenant schema migrations must be idempotent and expand/contract compatible (N and N+1 coexist during rollout).
- Money: `numeric(19,4)`; exchange rates: `numeric(19,8)`; timestamps: `timestamptz` (UTC).
- Entities needing audit implement `IAudited`; sensitive fields get `[AuditIgnore]`.
- Module DbContexts (platform database): register only with `AddModuleDbContext<T>(configuration, "<schema>")`, `HasDefaultSchema("<schema>")` in the model; the host migrates them at startup (ADR-0013). See [Platform.Persistence](../src/BuildingBlocks/Platform.Persistence/CLAUDE.md).
- Migration files (`**/Migrations/*.cs`) are generated code for analyzers and `dotnet format`; generate them with the local `dotnet ef` tool (`dotnet tool restore`).
- Tenant DbContexts (schema per tenant): register only with `AddTenantDbContext<T>`, tables unqualified (no `HasDefaultSchema`, no schema in `ToTable`), open connections with `Database.OpenConnection()`, never pool them. See [Platform.MultiTenancy](../src/BuildingBlocks/Platform.MultiTenancy/CLAUDE.md).
- PostgreSQL advisory lock keys must not repeat. Single objects use a one-key bigint constant; per-object locks use the two-key form `(namespace int, hashtext(name))`. Registry: error log schema `7310034283826852975`, module schema migrations (all modules) `2817640915523378164`, `public.tenant_schema_versions` creation `5482119318840672611`, tenant schemas namespace `1414745393`. Add new keys here.
- Code that waits for a session advisory lock or runs migrations sets its command timeout explicitly (0 = no limit, cancelled by the stopping token). "Database unavailable" means connecting failed or the connection is no longer open; `NpgsqlException.IsTransient` or `TimeoutException` alone do not say so on an open connection.
- `CREATE INDEX CONCURRENTLY` is not supported in migrations: instances waiting for the advisory lock hold a snapshot, so it deadlocks.

## Hosting
- A health check enforces its own timeout, shorter than the timeout of its registration (`DatabaseHealthCheck`: 2.5 s against 3 s), or `failureStatus` can be ignored on timeout.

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
- Host tests use `HostFactory` (tests/Platform.Host.Tests), never `WebApplicationFactory<Program>` directly, so a developer's `Ops` user secret is never read; a test that needs `Ops` sets it from `Platform.Testing`.
- With the fallback policy an unknown route answers 401, not 404, without a token: send one (`HostFactory.CreateAuthenticatedClient`) or call `/health/live`.
- Tests of background loops with fakes hold the loop at each step (for example a semaphore in the fake store) instead of letting it spin, and avoid fixed `Task.Delay` waits for "nothing happened".
- Coverage: ≥ 80% `src/`, ≥ 70% `samples/`. Enforced by the gate.
- Test names: `Method_State_Expected` or `Should_<behavior>_When_<condition>`.

## Git
- Single branch `main` (serial agents). One task = one commit.
- Conventional Commits with task id: `feat(tenants): create tenant [E04-T002]`.
- Never commit `.env`, secrets, or generated coverage files.
- The gate secret scan also reads prose: never write the word password or secret directly followed by a colon or equals sign in a task, doc or finding. Reword it, or add the file to `orchestrator/secret_allowlist.txt` with a reason (the entry skips the whole file). It also reads code: in tests, name a variable that holds a literal or generated password `credential`.

## Definition of Done (a task)
1. Acceptance criteria met.
2. Gate green: `dotnet build` (no warnings), `dotnet format --verify-no-changes`, `dotnet test`, coverage threshold.
3. New error codes, permissions, or endpoints documented where the task says.
4. No changes outside the files/modules the task allows.
