# Platform.Modules.Identity

Users of the tenants. Rules: [docs/architecture.md](../../../../docs/architecture.md) (module anatomy), [ADR-0015](../../../../docs/adr/0015-user-management.md).

## Boundaries
- Users live only in Keycloak: no table, no schema, no copy of names or emails.
- Every call takes the tenant id from `ICurrentUser`, never from the request. Every operation on one user first reads it with `FindAsync`; null = not found.
- Not tenants (Tenants), roles or permissions of users (Access).
- Contracts and events published or consumed: none yet.

## Keycloak
Features use `Users/ITenantUsers`, never HTTP. Settings `Platform:Keycloak` ([Platform.Keycloak](../../../BuildingBlocks/Platform.Keycloak/CLAUDE.md)) are required at startup.

- `TenantUser` holds personal data: log ids only.
- `TimeZone` is editable by the user in Keycloak: treat it as untrusted.
- Lists have `HasMore`, no total.

Errors and permissions go in `Domain/`.

## Golden slice
none yet

## Test
`dotnet test tests/Platform.Modules.Identity.Tests` (stub `HttpMessageHandler`, no Docker).
