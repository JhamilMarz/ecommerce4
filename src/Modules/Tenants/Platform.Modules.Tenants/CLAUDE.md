# Platform.Modules.Tenants

Tenant lifecycle (create, get, list, suspend, activate) and settings (locale, time zone, local and reference currency). Rules: [docs/architecture.md](../../../../docs/architecture.md) (module anatomy), [ADR-0003](../../../../docs/adr/0003-multitenancy.md), [ADR-0008](../../../../docs/adr/0008-i18n-time-currency.md).

## Boundaries
- Owns the tenant record. Not users (Identity), roles or menus (Access), exchange rates (Currencies), tenant schemas (`Platform.MultiTenancy`).
- Schema `tenants` in the `platform` database; table `tenants.tenants`.
- Tenant id = Keycloak organization id, never generated here. The key never changes.
- Contracts and events published or consumed: none yet.
- Error codes (`Domain/TenantsErrors.cs`): `TENANT.BUSY` (409, row lock not free within `TenantLocking.LockTimeout`; retry), `TENANT.KEY_TAKEN` (409), `TENANT.NOT_FOUND` (404).
- Permissions (`Domain/TenantsPermissions.cs`): `tenants.settings.read`, `tenants.settings.update` (`GET`/`PUT /api/tenants/current/settings`; tenant only from `ICurrentUser`).

## Domain
`Domain/Tenant`: change it only through `Create`, `Suspend`, `Activate`, `ChangeSettings`. Broken rules throw `ArgumentException`; validators check input before with the same rules (`Tenant.IsValidTimeZone`, ...).

## Keycloak
Features use `Organizations/ITenantOrganizations`, never HTTP. Settings `Platform:Keycloak` ([Platform.Keycloak](../../../BuildingBlocks/Platform.Keycloak/CLAUDE.md)) are required at startup.

## Golden slice
`Features/CreateTenant` (`POST /api/tenants`, platform admin). Copy with it:
- `TenantsModule`: one validator line in `AddServices`, one `Map<Feature>()` in `MapEndpoints`.
- Handler tests: `tests/Platform.Modules.Tenants.Tests/Features/CreateTenant` (`TenantsDatabase` fixture).
- Endpoint tests: `tests/Platform.Host.Tests/Tenants` (`PlatformApi` fixture: real host, `FakeKeycloak`), with the table of invalid fields.

Status changes (`SuspendTenant`, `ActivateTenant`; `POST /api/tenants/{id}/suspend|activate`): Keycloak first, then the database, both idempotent. One transaction holds the tenant row lock (`LockTenantAsync`, `SELECT ... FOR UPDATE`) across both; any new status change does the same. `UpdateTenantSettings` takes the same lock. `GET /api/tenants/{id}`: `GetTenant`.

Queries: copy `Features/ListTenants` (paged `GET /api/tenants`: `AsNoTracking`, DTO selected in the query).

## Migrations
After `dotnet tool restore`, from the repository root:

```
dotnet ef migrations add <Name> --project src/Modules/Tenants/Platform.Modules.Tenants --context TenantsDbContext --output-dir Persistence/Migrations
```

## Test
`dotnet test tests/Platform.Modules.Tenants.Tests` (needs Docker).
