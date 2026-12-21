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

## Not here
- Current user/tenant accessors (E03-T003), permissions and `RequirePermission` (E03-T005/T006), service-to-service tokens (E09), Keycloak realm setup (E04).
- Logging tokens or claim values: never.

## Test
`dotnet test tests/Platform.Auth.Tests` (no Docker needed). Tests use `FakeJwtIssuer` + `TrustFakeJwtIssuer` from `Platform.Testing`; they still need `Platform:Auth` settings, which startup validates.
