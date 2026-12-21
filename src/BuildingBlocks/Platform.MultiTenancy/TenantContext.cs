using Platform.Auth;

namespace Platform.MultiTenancy;

/// <summary>
/// Scoped. Reads the tenant of <see cref="ICurrentUser"/> on first use, unless one was set before. The current user
/// is optional so hosts without authentication (workers) can still set a tenant.
/// </summary>
internal sealed class TenantContext(IEnumerable<ICurrentUser> currentUsers) : ITenantContext
{
    private TenantInfo? _tenant;
    private bool _known;

    public TenantInfo? Tenant
    {
        get
        {
            if (!_known)
            {
                _tenant = FromCurrentUser();
                _known = true;
            }

            return _tenant;
        }
    }

    public void SetTenant(TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);

        var current = Tenant;
        if (current is not null && current != tenant)
        {
            throw new InvalidOperationException("The tenant of a scope cannot change; create a new scope.");
        }

        _tenant = tenant;
    }

    private TenantInfo? FromCurrentUser()
    {
        var tenant = currentUsers.LastOrDefault()?.Tenant;

        return tenant is null ? null : new TenantInfo(tenant.Id, tenant.Key);
    }
}
