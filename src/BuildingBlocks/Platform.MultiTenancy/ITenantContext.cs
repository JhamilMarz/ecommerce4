namespace Platform.MultiTenancy;

/// <summary>
/// The tenant of the current DI scope. In a request it comes from the token of the user; background code sets it
/// explicitly in a new scope (<see cref="MultiTenancyExtensions.CreateTenantScope"/>). Once known, it never changes
/// within the scope.
/// </summary>
public interface ITenantContext
{
    /// <summary>The tenant of the scope; null when the caller has no tenant and none was set.</summary>
    TenantInfo? Tenant { get; }

    /// <summary>Sets the tenant of the scope, for code that runs without a request.</summary>
    /// <exception cref="InvalidOperationException">The scope already has another tenant.</exception>
    void SetTenant(TenantInfo tenant);
}
