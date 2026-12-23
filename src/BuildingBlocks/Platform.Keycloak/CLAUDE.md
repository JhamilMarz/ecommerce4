# Platform.Keycloak

Access to the Keycloak Admin API with the service account: options, cached token, typed `HttpClient`. Rules: [ADR-0002](../../../docs/adr/0002-authentication-authorization.md), [docs/conventions.md](../../../docs/conventions.md) (Logging).

## Public API
```csharp
services.AddKeycloakAdminClient<KeycloakTenantOrganizations>();   // returns IHttpClientBuilder

// Typed client with an HttpClient constructor (real one: Tenants, Organizations/).
internal sealed class KeycloakTenantOrganizations(HttpClient http) : ITenantOrganizations
// BaseAddress = <BaseUrl>/admin/realms/<Realm>/ → relative URIs, no leading slash: "organizations".
```
- Options `Platform:Keycloak` (`PlatformKeycloakOptions`): `BaseUrl` (as this service reaches Keycloak; not the `Platform.Auth` authority; https outside `Development`), `Realm`, `ClientId`, `ClientSecret`. Missing or invalid → startup fails naming the key.
- Token: client credentials, one per process, shared by concurrent calls, renewed 30 s before expiry. Failures are not cached.
- 401 → new token, request repeated once with its body; a second 401 is returned.
- 10 s per attempt (`TaskCanceledException` with inner `TimeoutException`). Failed token request → `HttpRequestException`.
- Other statuses are returned as they are; the caller maps them.
- No redirects; logged headers are redacted.

## Rules
- No retry or resilience handlers: Keycloak may have executed the request (includes `ConfigureHttpClientDefaults`).
- Never log tokens, credentials or bodies. Exception messages of callers must not quote bodies.

## Not here
- Keycloak operations (owned by the module that uses them), tokens between platform services (E09), Keycloak SDKs.

## Test
`dotnet test tests/Platform.Keycloak.Tests` (stub `HttpMessageHandler`, no Docker).
