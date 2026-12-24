# Platform.Modules.Identity

Users of the tenants. Rules: [docs/architecture.md](../../../../docs/architecture.md) (module anatomy), [ADR-0015](../../../../docs/adr/0015-user-management.md).

## Boundaries
- Users live only in Keycloak: no table, no schema, no copy of names or emails.
- Every call takes the tenant id from `ICurrentUser`, never from the request. Only exception: `InviteTenantUser` (platform admin, tenant of the route, checked first with `IsTenantActiveAsync`). Invitation shared in `Features/UserInvitation.cs`. Every operation on one user first reads it with `FindAsync`; null = not found.
- Not tenants (Tenants), roles or permissions of users (Access).
- Contracts and events published or consumed: none yet.
- Error codes (`Domain/IdentityErrors.cs`): `IDENTITY.EMAIL_TAKEN` (409), `IDENTITY.USER_NOT_FOUND` (404), `IDENTITY.CANNOT_DISABLE_SELF` (422), `IDENTITY.CANNOT_ENABLE_SELF` (422: the token of a disabled user must not undo the disable), `IDENTITY.INVITATION_ACCEPTED` (422), `IDENTITY.USER_DISABLED` (422), `IDENTITY.TENANT_NOT_FOUND` (404), `IDENTITY.TENANT_SUSPENDED` (422).
- `POST /api/identity/tenants/{tenantId}/users`: platform admin only, no permission.
- Permissions (`Domain/IdentityPermissions.cs`): `identity.users.invite` (`POST /api/identity/users`, `POST /api/identity/users/{id}/invitation`), `identity.users.read` (`GET /api/identity/users`, `GET /api/identity/users/{id}`), `identity.users.update` (`PUT /api/identity/users/{id}`, `POST /api/identity/users/{id}/disable` and `/enable`).

## Keycloak
Features use `Users/ITenantUsers`, never HTTP. Required at startup: `Platform:Keycloak` ([Platform.Keycloak](../../../BuildingBlocks/Platform.Keycloak/CLAUDE.md)) and `Platform:Identity` (`PlatformIdentityOptions`: client, redirect URI and lifetime of the invitation).

- `TenantUser`, `NewTenantUser` and `TenantUserProfile` hold personal data: log ids only.
- `TimeZone` is editable by the user in Keycloak: treat it as untrusted.
- Lists have `HasMore`, no total.
- List members with `briefRepresentation=false`: the default omits `requiredActions` and attributes such as `zoneinfo`.
- `PUT users/{id}`: send the email with the attributes, or Keycloak clears it. Attributes are replaced as a whole: read `users/{id}` and send the others back (`UpdateAsync`). A body with only `enabled` keeps every field.
- Disabled users keep their sessions: disable, then end them (`EndSessionsAsync`). Disable and enable ignore cancellation from the first write on.
- Never put a user in a second organization: Keycloak allows it. `AddAsync` checks again after joining, because of parallel invitations. From the join on it ignores cancellation, and any failure removes the membership.
- `AddAsync` adopts the user a failed invitation left (same email, pending, enabled, no organization); any other existing email is taken.

## Golden slice
`Features/InviteUser` (`POST /api/identity/users`). Copy with it:
- `IdentityModule`: one validator line in `AddServices`, one `Map<Feature>()` in `MapEndpoints`.
- User data in a request: rules of `Features/UserRules.cs`, as strict as the user profile of Keycloak.
- Handler tests: `tests/Platform.Modules.Identity.Tests/Features/InviteUser` (stub `ITenantUsers`). HTTP calls: `TenantUsers*Tests`.
- Endpoint tests: `tests/Platform.Host.Tests/Identity` (`PlatformApi` fixture: real host, `FakeKeycloak`, `Logs`), with the table of invalid fields and the check that logs have no personal data.

## Test
`dotnet test tests/Platform.Modules.Identity.Tests` (stubs, no Docker).
