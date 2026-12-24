# Platform.Testing

Shared test support. Only test projects reference it; never production code. Rules: [docs/conventions.md](../../../docs/conventions.md) (testing), [docs/architecture.md](../../../docs/architecture.md).

## Public API
Namespace `Platform.Testing`.

- `PostgresFixture`: one PostgreSQL container per test assembly (xUnit v3 `IAsyncLifetime`). Uses the Docker daemon; Docker missing → `InvalidOperationException` (a failing run, never a skipped one).
- `PostgresFixture.Image`: `postgres:18-alpine`. Must match `deploy/docker-compose.yml`.
- `CreateDatabaseAsync(CancellationToken = default)`: new empty database, returns its connection string. Each database pools connections: very many in one assembly can reach the Postgres `max_connections` (100).

```csharp
[assembly: AssemblyFixture(typeof(PostgresFixture))]

// A module fixture builds its DbContext on the new database (see TenantsDatabase in the Tenants tests).
public sealed class TenantsDatabase(PostgresFixture postgres) : IAsyncLifetime
// connectionString = await postgres.CreateDatabaseAsync(cancellationToken);
```

### FakeJwtIssuer
In-memory RS256 key, no Keycloak, no network. Fixed `Issuer`/`Audience` constants. Optional `TimeProvider`; dispose it. Never reference `Platform.Auth`.
- `CreateTenantUserToken(userId, tenantKey, tenantId, roleIds?, locale?, zone?, extraClaims?)`: `sub`, `organization` object, `roles` array, `locale`, `zoneinfo`.
- `CreatePlatformAdminToken(userId, locale?, zone?, extraClaims?)`: `realm_access.roles` has `platform-admin`, no `organization`.
- Every token is an access token: `typ=Bearer` is added unless the claims set `typ`.
- `CreateToken(claims)`: valid token with these claims. Negative: `CreateExpiredToken`, `CreateTokenSignedByOtherKey`, `CreateTokenWithWrongIssuer`, `CreateTokenWithWrongAudience`.
- `services.TrustFakeJwtIssuer(issuer)`: every `JwtBearerOptions` trusts it. Changes only key, issuer, audience and metadata. Uses `ConfigureAll`: register it after `AddPlatformAuth` (in a test host: `ConfigureTestServices`), or the real setup overrides it.
  - Algorithms, skew, claim names and token checks are the host's own (`AddPlatformAuth` in production hosts). The test host still needs `Platform:Auth` `Authority` and `Audience` set (any valid values).

### KeycloakFixture
Real Keycloak with the realm of `deploy/keycloak/platform-realm.json`, ~30 s. Only in tests tagged `[Trait("Category", "E2E")]` (the gate skips them), as `IClassFixture` or `ICollectionFixture` (several classes, one container) so other runs never start it. Docker missing → `InvalidOperationException`. Ports are published on 127.0.0.1 only (needs a local Docker daemon).
- `Image` (must match compose; a test checks it), `BaseAddress`, `Authority`; credentials generated per start: `ProvisionerSecret`, `SuperadminPassword`, `AdminPassword`.
- `GetUserTokenAsync(user, password)` (client `platform-dev`), `LogInAsync(user, password)` + `RefreshAsync(refreshToken)` (`null` on `invalid_grant`), `GetProvisionerTokenAsync()` (organizations and tenant users, never `superadmin` or roles: ADR-0015), `GetAdminTokenAsync()` (master realm: everything else).
- Starts Mailpit (`MailpitImage`, must match compose) in the network of Keycloak. `GetEmailsAsync(recipient)`: emails received (`ReceivedEmail`: `From`, `To`, `Subject`, `Text`), newest first; sender is `SenderAddress`. No polling needed.
- Brute force protection is on: two failed logins of one user within a second lock it for a minute. Use a new user per test that fails a login, never `superadmin`.

## Not here
- Test runner (only the xUnit extensibility package is referenced), fixtures of one module (keep in its test project), production helpers (keep in their building block).

## Test
`dotnet test tests/Platform.Testing.Tests` (needs Docker).
