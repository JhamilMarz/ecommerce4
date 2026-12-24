using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace Platform.MultiTenancy;

/// <summary>
/// Singleton per DbContext type. Keeps the schemas known to be migrated in memory; the first caller of a tenant starts
/// one migration and concurrent callers wait for the same task. The run stops only with the host. A failed or stopped
/// run is forgotten, so the next call retries.
/// </summary>
internal sealed class TenantSchemaProvisioner<TContext>(ITenantSchemaMigrator migrator, IHostApplicationLifetime lifetime)
    where TContext : DbContext
{
    // Lazy: GetOrAdd may call its factory on several threads; only the stored Lazy is ever started.
    private readonly ConcurrentDictionary<string, Lazy<Task>> _schemas = new(StringComparer.Ordinal);

    /// <summary>Cancels the shared runs; cancelled before the hosted services are asked to stop.</summary>
    public CancellationToken Stopping => lifetime.ApplicationStopping;

    /// <summary>
    /// Completes when the schema of <paramref name="tenant"/> is migrated. Completed schemas cost no I/O.
    /// <paramref name="cancellationToken"/> ends only the wait of this caller.
    /// </summary>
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
            // The migrator has no command timeout, so without the stopping token a blocked run would never end.
            await Task.Yield();
            await migrator.MigrateAsync<TContext>(tenant, Stopping).ConfigureAwait(false);
        }
        catch
        {
            _schemas.TryRemove(tenant.Schema, out _);
            throw;
        }
    }
}
