using Microsoft.EntityFrameworkCore;
using Platform.Modules.Tenants.Domain;

namespace Platform.Modules.Tenants.Persistence;

internal static class TenantLocking
{
    /// <summary>
    /// Reads a tenant and locks its row until the current transaction ends. A request that waited for the lock reads
    /// what the previous one committed.
    /// </summary>
    public static Task<Tenant?> LockTenantAsync(
        this TenantsDbContext db,
        Guid id,
        CancellationToken cancellationToken) =>
        db.Tenants
            .FromSql($"SELECT * FROM tenants.tenants WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
}
