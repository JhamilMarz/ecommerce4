using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace Platform.MultiTenancy;

/// <summary>
/// Singleton per DbContext type. Keeps the schemas known to be migrated in memory; the first caller of a tenant starts
/// one migration and concurrent callers wait for the same task. A failed run is forgotten, so the next call retries.
/// </summary>
internal sealed class TenantSchemaProvisioner<TContext>(ITenantSchemaMigrator migrator)
    where TContext : DbContext
{
    // Lazy: GetOrAdd may call its factory on several threads; only the stored Lazy is ever started.
    private readonly ConcurrentDictionary<string, Lazy<Task>> _schemas = new(StringComparer.Ordinal);

    /// <summary>Completes when the schema of <paramref name="tenant"/> is migrated. Completed schemas cost no I/O.</summary>
    public Task EnsureAsync(TenantInfo tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenant);

        var entry = _schemas.GetOrAdd(tenant.Schema, _ => new Lazy<Task>(() => RunAsync(tenant)));
        var task = entry.Value;
        return task.IsCompletedSuccessfully ? Task.CompletedTask : task.WaitAsync(cancellationToken);
    }

    private async Task RunAsync(TenantInfo tenant)
    {
        try
        {
            // The shared run ignores the token of the request that started it: other requests wait for it too.
            await Task.Yield();
            await migrator.MigrateAsync<TContext>(tenant, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            _schemas.TryRemove(tenant.Schema, out _);
            throw;
        }
    }
}
