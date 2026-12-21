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

```csharp
builder.Services.AddTenantDbContext<ProductsDbContext>(connectionString);

await using var scope = scopeFactory.CreateTenantScope(tenant);   // background job
var db = scope.ServiceProvider.GetRequiredService<ProductsDbContext>();
```

## Rules
- Tenant tables are unqualified (no `ToTable(schema)`, no `HasDefaultSchema`). `search_path` is the tenant schema only: `public` never resolves.
- A connection opened without a tenant throws `InvalidOperationException` before it opens: a bug, never a fallback schema.
- Npgsql resets session state (`DISCARD ALL`) when a connection returns to the pool; never set `No Reset On Close`.
- Never `AddDbContextPool` for a tenant DbContext: the interceptor is per scope.
- Connections opened outside EF (`GetDbConnection().Open()`) skip the interceptor; use `Database.OpenConnection()`.

## Not here
- Creating and migrating tenant schemas (E03-T008), tenant lifecycle and suspension (E04).

## Test
`dotnet test tests/Platform.MultiTenancy.Tests` (needs Docker).
