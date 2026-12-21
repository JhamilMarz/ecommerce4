namespace Platform.Auth;

/// <summary>Answers whether the current user holds a permission, from the cached role → permissions map.</summary>
public interface IPermissionChecker
{
    /// <summary>
    /// True when a role of the current user grants <paramref name="permission"/> in the current tenant. False for
    /// anonymous users and users without tenant.
    /// </summary>
    /// <exception cref="ArgumentException">The name does not match <c>&lt;module&gt;.&lt;resource&gt;.&lt;action&gt;</c> (lowercase).</exception>
    Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken);
}
