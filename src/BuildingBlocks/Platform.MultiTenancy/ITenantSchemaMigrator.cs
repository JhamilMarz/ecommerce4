using Microsoft.EntityFrameworkCore;

namespace Platform.MultiTenancy;

/// <summary>
/// Creates the schema of a tenant when missing and applies the pending EF Core migrations of a tenant DbContext to
/// it, recording the version in <c>public.tenant_schema_versions</c> (ADR-0003). Safe to call from many instances at
/// once: one advisory lock per schema serializes them. Used by lazy provisioning and by the startup runner.
/// </summary>
public interface ITenantSchemaMigrator
{
    /// <summary>
    /// Brings the schema of <paramref name="tenant"/> to the latest migration of <typeparamref name="TContext"/>.
    /// When the recorded version is already the latest, it only reads the version row: no lock, no DDL.
    /// </summary>
    /// <typeparam name="TContext">A DbContext registered with <c>AddTenantDbContext</c>.</typeparam>
    /// <param name="tenant">Tenant whose schema is migrated.</param>
    /// <param name="cancellationToken">Cancels the run; applied migrations stay applied.</param>
    /// <returns>True when this call applied migrations or created the version row; false when it was up to date.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TContext"/> has no migrations.</exception>
    /// <remarks>A failing migration propagates its exception and leaves the version row unchanged.</remarks>
    Task<bool> MigrateAsync<TContext>(TenantInfo tenant, CancellationToken cancellationToken = default)
        where TContext : DbContext;
}
