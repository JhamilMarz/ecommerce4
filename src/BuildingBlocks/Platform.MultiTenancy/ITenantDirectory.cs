namespace Platform.MultiTenancy;

/// <summary>
/// Optional list of every tenant, also those without a tenant schema yet. The host registers an implementation; nothing
/// is registered by default. The startup migration runner resolves it in its own DI scope.
/// </summary>
public interface ITenantDirectory
{
    /// <summary>Every tenant of the platform. A failure is recorded by the caller.</summary>
    Task<IReadOnlyList<TenantInfo>> ListAsync(CancellationToken cancellationToken);
}
