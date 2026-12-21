# Platform.Testing

Shared test support. Only test projects reference it; never production code. Rules: [docs/conventions.md](../../../docs/conventions.md) (testing), [docs/architecture.md](../../../docs/architecture.md).

## Public API
Namespace `Platform.Testing`.

- `PostgresFixture`: one PostgreSQL container per test assembly (xUnit v3 `IAsyncLifetime`). Uses the Docker daemon of the environment.
- `PostgresFixture.Image`: `postgres:18-alpine`. Must match `deploy/docker-compose.yml`.
- `CreateDatabaseAsync(CancellationToken = default)`: new empty database, returns its connection string.

```csharp
[assembly: AssemblyFixture(typeof(PostgresFixture))]

public sealed class TenantRepositoryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Stores_tenant()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        // open the context with connectionString, then assert
    }
}
```

Docker missing → `InvalidOperationException`: a failing run, never a skipped one.

## Not here
- Fake JWT issuer: planned, E03.
- Test runner: only the xUnit extensibility package is referenced here.
- Fixtures of one module: keep them in that module's test project.
- Production helpers: they belong in the building block they serve.

## Test
`dotnet test tests/Platform.Testing.Tests` (needs Docker).
