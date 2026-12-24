# Platform.MultiTenancy

Tenant of the current scope and schema-per-tenant DbContexts: one connection string (one pool) and one EF Core model for every tenant; a connection interceptor sets `search_path`. Rules: [ADR-0003](../../../docs/adr/0003-multitenancy.md), [docs/architecture.md](../../../docs/architecture.md) (data).

## Public API
Namespace `Platform.MultiTenancy`.

- `TenantInfo(Guid id, string key)`: `Id`, `Key`, `Schema` (`t_<key>`). Empty id or key outside `[a-z0-9_]{3,30}` → `ArgumentException`. `TenantInfo.IsValidKey(key)`.
- `ITenantContext` (scoped): `Tenant` (`TenantInfo` or null), `SetTenant(tenant)`.
  - Request: tenant of `ICurrentUser` (call `AddPlatformAuth` first). No tenant (anonymous, platform admin, bad token tenant) → null.
  - The tenant of a scope never changes once known: `SetTenant` with another tenant → `InvalidOperationException`; same tenant → no-op.
- `services.AddPlatformMultiTenancy()`: registers `ITenantContext`. Works without auth (workers): only set tenants exist.
- `services.AddTenantDbContext<TContext>(connectionString, npgsql?)`: the only way to register a tenant DbContext. Adds `UseNpgsql` + the interceptor and calls `AddPlatformMultiTenancy`. Connection string with `No Reset On Close` or `Multiplexing` → `ArgumentException`.
- `scopeFactory.CreateTenantScope(tenant)`: `AsyncServiceScope` with the tenant set; background work, no `HttpContext`. Dispose it.
- `ITenantSchemaMigrator` (singleton, from `AddPlatformMultiTenancy`; adds `TimeProvider.System` if none): `MigrateAsync<TContext>(tenant, ct)` → `true` when it migrated, `false` when up to date.
  - Up to date (recorded migration ≥ latest of the DbContext, ordinal): one `SELECT`, no lock, no DDL, no EF migrator.
  - Otherwise, under a session advisory lock per schema (`pg_advisory_lock(1414745393, hashtext(schema))`): creates `public.tenant_schema_versions` (own xact lock), `CREATE SCHEMA IF NOT EXISTS`, `Database.MigrateAsync`, then upserts the version row (`migrated_at` from `TimeProvider`). No command timeout for the lock and the migrations, whatever the connection string says (`ct` still cancels; unlock: 10 s).
  - A failing migration propagates; the version row stays; the next run resumes. A failed unlock is only logged (`Warning`; the session end releases the lock). No migrations in `TContext` → `InvalidOperationException`. `CREATE INDEX CONCURRENTLY` is not supported (waiters hold a snapshot).
  - `public.tenant_schema_versions` (product DB): `schema_name`, `db_context` (type name), `tenant_id`, `tenant_key`, `last_migration`, `migrated_at`; PK (`schema_name`, `db_context`).
- Lazy provisioning, opt-in: `services.AddTenantSchema<TContext>()` + `app.UseTenantSchema<TContext>()` after authentication (needs `IErrorLog`). No tenant → untouched. Ready schemas in memory: later requests do no I/O. Concurrent first requests share one `MigrateAsync`; a request token ends only its own wait, `IHostApplicationLifetime.ApplicationStopping` cancels the run (not marked ready, a later call starts a new one). Failure → 500 `GENERAL.UNEXPECTED` + error log entry, not marked ready, next request retries.
- Startup runner: `AddTenantSchema<TContext>()` also registers a `BackgroundService`. One pass at startup, one tenant at a time, over the tenants of `TContext` in `public.tenant_schema_versions`, through the same provisioner (locks, ready set) as lazy provisioning. A failing tenant → `Error` log + `IErrorLog` entry with `TenantId`; the rest continue. Shutdown cancels the tenant in flight and ends the pass, logging no failure. `Platform:MultiTenancy:MigrateOnStartup` (default true); false → nothing runs. Tenants never provisioned have no row: only a directory or lazy provisioning reaches them.
- `ITenantDirectory` (optional, host registers it): `ListAsync(ct)` → every tenant. The runner migrates recorded tenants first, then the others of the directory, once per id. Same id with another key, or same key with another id → skipped, `Warning`. Directory fails → `Error` log + `IErrorLog` entry.

```csharp
builder.Services.AddTenantDbContext<TContext>(connectionString);  // TContext: the product DbContext
await using var scope = scopeFactory.CreateTenantScope(tenant);   // background job
var db = scope.ServiceProvider.GetRequiredService<TContext>();
```

## Rules
- Tenant tables are unqualified (no `ToTable(schema)`, no `HasDefaultSchema`, no `MigrationsHistoryTable` schema). `search_path` is the tenant schema only: `public` never resolves; tables and `__EFMigrationsHistory` land in the tenant schema.
- A connection opened without a tenant throws `InvalidOperationException` before it opens: a bug, never a fallback schema.
- Never `AddDbContextPool` for a tenant DbContext (the interceptor is per scope), never `No Reset On Close` (Npgsql resets session state when a connection returns to the pool).
- Connections opened outside EF (`GetDbConnection().Open()`) skip the interceptor; use `Database.OpenConnection()`.

## Not here
- Tenant lifecycle and suspension (Tenants module). Schema deletion does not exist.

## Test
`dotnet test tests/Platform.MultiTenancy.Tests` (needs Docker).
