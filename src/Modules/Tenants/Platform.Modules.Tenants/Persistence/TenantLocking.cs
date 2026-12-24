using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Modules.Tenants.Domain;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Persistence;

internal static class TenantLocking
{
    /// <summary>Longest wait for the row lock. Shorter than the command timeout, so the wait ends with a code.</summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Reads a tenant and locks its row until the current transaction ends. A request that waited for the lock reads
    /// what the previous one committed. Fails with <see cref="TenantsErrors.NotFound"/>, or with
    /// <see cref="TenantsErrors.Busy"/> when the lock is not free within <see cref="LockTimeout"/>.
    /// </summary>
    public static async Task<Result<Tenant>> LockTenantAsync(
        this TenantsDbContext db,
        Guid id,
        CancellationToken cancellationToken)
    {
        // Local to the transaction: the pooled connection keeps its own setting.
        var milliseconds = LockTimeout.TotalMilliseconds.ToString(CultureInfo.InvariantCulture);
        await db.Database.ExecuteSqlAsync(
            $"SELECT set_config('lock_timeout', {milliseconds}, true)",
            cancellationToken);

        try
        {
            var tenant = await db.Tenants
                .FromSql($"SELECT * FROM tenants.tenants WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            return tenant is null ? TenantsErrors.NotFound : tenant;
        }
        catch (Exception exception) when (IsLockTimeout(exception))
        {
            return TenantsErrors.Busy;
        }
    }

    // EF Core wraps the PostgreSQL exception of a transient failure.
    private static bool IsLockTimeout(Exception? exception) =>
        exception is not null
        && (exception is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable }
            || IsLockTimeout(exception.InnerException));
}
