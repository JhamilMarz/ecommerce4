# Platform.Persistence

DbContexts of platform modules: one schema per module in the `platform` database, migrated by the host at startup. Rules: [ADR-0013](../../../docs/adr/0013-module-schema-migrations.md), [docs/conventions.md](../../../docs/conventions.md) (persistence).

## Public API
Namespace `Platform.Persistence`.

- `services.AddModuleDbContext<TContext>(configuration, "tenants")`: the only way to register a module DbContext. Connection string `Platform` (`PersistenceExtensions.ConnectionStringName`); history table `<schema>.__EFMigrationsHistory`. Call after `AddPlatformWeb` (needs `IErrorLog`). Schema not snake_case → `ArgumentException`; same DbContext or schema twice → `InvalidOperationException`.
  - Background service per DbContext; the host starts without waiting. Under session advisory lock `2817640915523378164` (one for all modules and instances): `CREATE SCHEMA IF NOT EXISTS`, then `MigrateAsync` when migrations are pending. No command timeout for the lock and the migrations.
  - Cannot connect (transient) or connection lost → `Warning` (exception type only), retry after 2 s doubling to 1 min (`TimeProvider`). Any other failure (also wrong password, missing database) → `Error` + `IErrorLog` entry, same retries. Missing or empty connection string → one `Warning`, no attempt.
  - `CREATE INDEX CONCURRENTLY` is not supported: instances waiting for the lock hold a snapshot, so it deadlocks.
  - `/health/ready`: check `module-schemas` answers 503 until every module schema is migrated; memory only, never waits.
- `ModuleDbContextFactory<TContext>(schema)`: design-time factory base, so the module project is its own `dotnet ef` startup project.

```csharp
// TenantsModule.AddServices
services.AddModuleDbContext<TenantsDbContext>(configuration, "tenants");
// Persistence/TenantsDbContextFactory.cs
internal sealed class TenantsDbContextFactory() : ModuleDbContextFactory<TenantsDbContext>("tenants");
// TenantsDbContext.OnModelCreating
modelBuilder.HasDefaultSchema("tenants");
```

Paging (every list endpoint): `IPageRequest`, `PageRequest` (`page` 1, `pageSize` 20, max 100), `PageRequestRules`, `Page<T>`, `ToPageAsync` on an ordered query (end the order with a unique column).
```csharp
// query record : IPageRequest (Page, PageSize); validator ctor: this.AddPageRequestRules();
var page = await db.Tenants.AsNoTracking().OrderBy(t => t.Key)   // Key is unique
    .ToPageAsync(query, t => new ListTenantsItem(t.Id, t.Key, t.Name, ..., t.CreatedAt), cancellationToken);
```

## Add a migration
Module project: `<PackageReference Include="Microsoft.EntityFrameworkCore.Design" PrivateAssets="all" />`, a direct reference to `Microsoft.EntityFrameworkCore.Relational` (else dependents fail with MSB3277/CS1705) and the factory above. Then `dotnet tool restore` and:
`dotnet ef migrations add <Name> --project src/Modules/<M>/Platform.Modules.<M> --context <M>DbContext --output-dir Persistence/Migrations`
`**/Migrations/*.cs` is generated code (`.editorconfig`). Never edit an applied migration; expand/contract only.

## Not here
- Tenant schemas (`Platform.MultiTenancy`), audit interceptor and outbox (E08), cursor paging, client sorting.

## Test
`dotnet test tests/Platform.Persistence.Tests` (needs Docker).
