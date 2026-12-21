using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace Platform.Auth;

/// <summary>Permission check over <see cref="IPermissionSource"/>, cached per tenant with <see cref="HybridCache"/>.</summary>
internal sealed partial class PermissionChecker(
    ICurrentUser user,
    HybridCache cache,
    IOptions<PlatformAuthOptions> options,
    IServiceProvider services) : IPermissionChecker
{
    public async Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(permission);
        if (!PermissionName().IsMatch(permission))
        {
            throw new ArgumentException(
                "Permission must match <module>.<resource>.<action> in lowercase.", nameof(permission));
        }

        // Optional at registration so hosts and tests start without one; a missing source is a host bug at first use.
        var source = services.GetService(typeof(IPermissionSource)) as IPermissionSource
            ?? throw new InvalidOperationException(
                $"No {nameof(IPermissionSource)} is registered. The host must register one.");

        if (user.Tenant is not { } tenant || user.RoleIds.Count == 0)
        {
            return false;
        }

        var entryOptions = new HybridCacheEntryOptions
        {
            Expiration = options.Value.PermissionCacheTtl,
            LocalCacheExpiration = options.Value.PermissionCacheTtl,
        };

        var map = await cache.GetOrCreateAsync(
            $"platform:auth:permissions:{tenant.Id:N}",
            (source, tenantId: tenant.Id),
            static async (state, ct) => ToCacheable(await state.source.GetRolePermissionsAsync(state.tenantId, ct)),
            entryOptions,
            cancellationToken: cancellationToken);

        foreach (var roleId in user.RoleIds)
        {
            if (map.TryGetValue(roleId, out var permissions) && Array.IndexOf(permissions, permission) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<Guid, string[]> ToCacheable(IReadOnlyDictionary<Guid, IReadOnlySet<string>> map)
    {
        var result = new Dictionary<Guid, string[]>(map.Count);
        foreach (var (roleId, permissions) in map)
        {
            result[roleId] = [.. permissions];
        }

        return result;
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex PermissionName();
}
