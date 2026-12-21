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
- Metadata and signing keys come from the authority (cached by the JWT handler); clock skew 30 s; HTTPS metadata outside `Development`.
- Claims keep their JWT names in `HttpContext.User` (`sub`, `organization`, `roles`); `Identity.Name` is `sub`.
- Every endpoint requires an authenticated user unless it calls `.AllowAnonymous()` (fallback policy).
- 401: Problem Details `GENERAL.UNAUTHORIZED` + `WWW-Authenticate: Bearer ...`. 403 (any denied policy): `GENERAL.FORBIDDEN`.

### Current user
Inject `ICurrentUser` (scoped, registered by `AddPlatformAuth`); never read raw claims. Claims are read once per request.
- `IsAuthenticated`, `UserId` (`sub`), `Tenant` (`CurrentTenant(Key, Id)` or null), `RoleIds` (tenant role ids of `roles`), `Locale`, `TimeZone` (`zoneinfo`), `IsPlatformAdmin`.
- Anonymous: `IsAuthenticated == false`, `UserId == Guid.Empty`, no tenant, no roles, null strings.
- No tenant (null): zero or several organizations, malformed JSON, key outside `[a-z0-9_]{3,30}`, missing/invalid id. Logged once per request at `Warning` with the user id only (not for platform admins, who have no tenant by design).
- `IsPlatformAdmin` only from `realm_access.roles` containing `platform-admin`; `roles` never grants it.
- Log scope and error log: `UsePlatformAuth` adds `TenantId`/`UserId` (ids only) to the log scope after authentication; unhandled exceptions store them as `tenant_id`/`user_id`. Anonymous: neither; no tenant: only `UserId`. Implemented through the internal `IRequestIdentitySource` of `Platform.Web`.
- A token whose `sub` is not a Guid is rejected: 401 `GENERAL.UNAUTHORIZED`.

## Not here
- Permissions and `RequirePermission` (E03-T005/T006), service-to-service tokens (E09), Keycloak realm setup (E04).
- Logging tokens or claim values: never.

## Test
`dotnet test tests/Platform.Auth.Tests` (no Docker needed). Tests use `FakeJwtIssuer` + `TrustFakeJwtIssuer` from `Platform.Testing`; they still need `Platform:Auth` settings, which startup validates.
