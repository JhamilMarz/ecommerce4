# Platform.Auth

Authentication and authorization shared by every service: local validation of Keycloak access tokens, fallback policy, 401/403 Problem Details. Rules: [ADR-0002](../../../docs/adr/0002-authentication-authorization.md), [docs/errors.md](../../../docs/errors.md), [docs/architecture.md](../../../docs/architecture.md) (request flow).

## Public API
Host (`Program.cs`), in this order:
```csharp
builder.Services.AddPlatformWeb();
builder.Services.AddPlatformAuth();   // JWT bearer, fallback policy, 401/403 Problem Details, options checked at startup
// ...
var app = builder.Build();
app.UsePlatformWeb();
app.UsePlatformAuth();                // UseAuthentication + UseAuthorization
app.MapModules();
```

- Options `Platform:Auth` (`PlatformAuthOptions`): `Authority` (realm URL; https outside `Development`), `Audience`. Missing or invalid → startup fails naming the key.
- Keys come from the authority (cached by the JWT handler), never from token headers (`jku`, `x5u`, `jwk`); no keys → 401. Clock skew 30 s. Only RS256, only access tokens (claim `typ` = `Bearer`; ID/refresh → 401).
- Claims keep JWT names in `HttpContext.User`; `Identity.Name` is `sub`. Endpoints require a user unless `.AllowAnonymous()` (fallback policy).
- 401: Problem Details `GENERAL.UNAUTHORIZED` + `WWW-Authenticate: Bearer ...`. 403 (any denied policy): `GENERAL.FORBIDDEN`.

### Current user
Inject `ICurrentUser` (scoped, registered by `AddPlatformAuth`); never read raw claims. Claims are read once per request.
- `IsAuthenticated`, `UserId` (`sub`), `Tenant` (`organization`: `CurrentTenant(Key, Id)` or null), `RoleIds` (tenant role ids of `roles`), `Locale`, `TimeZone` (`zoneinfo`), `IsPlatformAdmin`.
- Anonymous: `IsAuthenticated == false`, `UserId == Guid.Empty`, no tenant, no roles, null strings.
- No tenant (null): zero or several organizations, malformed JSON, key outside `[a-z0-9_]{3,30}`, missing/invalid id. Logged once per request at `Warning` with the user id only (not for platform admins, who have no tenant by design).
- `IsPlatformAdmin` only from `realm_access.roles` containing `platform-admin`; `roles` never grants it.
- Log scope and error log: `UsePlatformAuth` adds `TenantId`/`UserId` (ids only) to the log scope after authentication; unhandled exceptions store them as `tenant_id`/`user_id`. Anonymous: neither; no tenant: only `UserId`. Implemented through the internal `IRequestIdentitySource` of `Platform.Web`.
- A token whose `sub` is not a Guid is rejected: 401 `GENERAL.UNAUTHORIZED`. Security log (category `Platform.Auth.Security`, `Warning`): one entry per rejected token (failure type; anonymous endpoints too), per 401 without token (`MissingToken`) and per 403 (user and tenant ids). Route template only, never the path or the exception message.
### Permission check
Inject `IPermissionChecker` (scoped): `HasPermissionAsync("x.y.z", ct)`; bad name → `ArgumentException`; false for no tenant/roles/unknown role.
- Host registers `IPermissionSource` (tenant id → role id → permissions); missing → `InvalidOperationException` at first check.
- Cached per tenant (`HybridCache`, memory, failures not cached); `Platform:Auth:PermissionCacheTtl` default `00:05:00`, > 0.
- `.RequirePermission("x.y.z")` / `.RequirePlatformAdmin()` on endpoints and groups; several calls = all required; bad name → `ArgumentException` at map time. Platform admin is denied (403) on `RequirePermission`; tenant users on `RequirePlatformAdmin`. Every host endpoint calls one of them, or is listed with a reason in `tests/Platform.Host.Tests/EndpointAccessTests.cs`.

## Not here
- Service tokens (E09), realm setup (`deploy/keycloak/platform-realm.json`). Logging tokens or claim values: never.

## Test
`dotnet test tests/Platform.Auth.Tests` (no Docker needed). Tests use `FakeJwtIssuer` + `TrustFakeJwtIssuer` from `Platform.Testing`; they still need `Platform:Auth` settings, which startup validates.
