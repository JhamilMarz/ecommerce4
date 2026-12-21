namespace Platform.Auth;

/// <summary>
/// Where the role → permissions map of a tenant comes from. The Access module implements it in the platform;
/// products call the platform over HTTP. Results are cached by <see cref="IPermissionChecker"/>, so
/// implementations do not cache. Exceptions propagate and are not cached.
/// </summary>
public interface IPermissionSource
{
    /// <summary>Role id → permissions (<c>module.resource.action</c>) granted by that role in the tenant.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> GetRolePermissionsAsync(
        Guid tenantId,
        CancellationToken cancellationToken);
}
