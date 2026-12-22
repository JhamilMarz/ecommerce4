# Platform.Modules.Tenants

Tenant lifecycle (create, suspend) and settings (locale, time zone, local and reference currency). Rules: [docs/architecture.md](../../../../docs/architecture.md) (module anatomy), [ADR-0003](../../../../docs/adr/0003-multitenancy.md), [ADR-0008](../../../../docs/adr/0008-i18n-time-currency.md).

## Boundaries
- Owns the tenant record. Not users (Identity), roles or menus (Access), exchange rates (Currencies), tenant schemas (`Platform.MultiTenancy`).
- Schema `tenants` in the `platform` database; table `tenants.tenants`.
- Tenant id = Keycloak organization id, never generated here. The key never changes.
- Contracts and events published or consumed: none yet.
- Error codes: none yet (`Domain/TenantsErrors.cs` when the first one is needed).

## Domain
`Domain/Tenant`: change it only through `Create`, `Suspend`, `Activate`, `ChangeSettings`. Broken rules throw `ArgumentException`; validate input before calling.

## Keycloak
Features use `Organizations/ITenantOrganizations`, never HTTP. Settings `Platform:Keycloak` ([Platform.Keycloak](../../../BuildingBlocks/Platform.Keycloak/CLAUDE.md)) are required at startup.

## Golden slice
none yet

## Migrations
After `dotnet tool restore`, from the repository root:

```
dotnet ef migrations add <Name> --project src/Modules/Tenants/Platform.Modules.Tenants --context TenantsDbContext --output-dir Persistence/Migrations
```

## Test
`dotnet test tests/Platform.Modules.Tenants.Tests` (needs Docker).
