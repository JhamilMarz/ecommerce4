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

### FakeJwtIssuer
In-memory RS256 key, no Keycloak, no network. Fixed `Issuer`/`Audience` constants. Optional `TimeProvider`; dispose it. Never reference `Platform.Auth`.
- `CreateTenantUserToken(userId, tenantKey, tenantId, roleIds?, locale?, zone?, extraClaims?)`: `sub`, `organization` object, `roles` array, `locale`, `zoneinfo`.
- `CreatePlatformAdminToken(userId, locale?, zone?, extraClaims?)`: `realm_access.roles` has `platform-admin`, no `organization`.
- `CreateToken(claims)`: valid token with exactly these claims. Negative: `CreateExpiredToken`, `CreateTokenSignedByOtherKey`, `CreateTokenWithWrongIssuer`, `CreateTokenWithWrongAudience`.
- `services.TrustFakeJwtIssuer(issuer)`: every `JwtBearerOptions` trusts it (key, issuer, audience, no metadata, no skew, `MapInboundClaims=false`).

## Not here
- Test runner: only the xUnit extensibility package is referenced here.
- Fixtures of one module (keep in its test project) and production helpers (keep in their building block).

## Test
`dotnet test tests/Platform.Testing.Tests` (needs Docker).
