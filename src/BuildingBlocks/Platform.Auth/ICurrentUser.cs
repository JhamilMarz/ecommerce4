namespace Platform.Auth;

/// <summary>Tenant of the caller, read from the <c>organization</c> claim.</summary>
/// <param name="Key">Tenant key, pattern <c>[a-z0-9_]{3,30}</c>.</param>
/// <param name="Id">Tenant id.</param>
public sealed record CurrentTenant(string Key, Guid Id);

/// <summary>
/// The caller, read once per request from the token claims. Handlers, the permission check and tenant
/// resolution read the user here, never from raw claims. Anonymous requests give empty values, never exceptions.
/// </summary>
public interface ICurrentUser
{
    /// <summary>True when the request carries a valid token.</summary>
    bool IsAuthenticated { get; }

    /// <summary>Claim <c>sub</c>; <see cref="Guid.Empty"/> when anonymous.</summary>
    Guid UserId { get; }

    /// <summary>Tenant of the token; null when anonymous or when the token has no usable tenant.</summary>
    CurrentTenant? Tenant { get; }

    /// <summary>Tenant role ids of the claim <c>roles</c>. Not platform roles.</summary>
    IReadOnlyList<Guid> RoleIds { get; }

    /// <summary>Claim <c>locale</c>, or null.</summary>
    string? Locale { get; }

    /// <summary>Claim <c>zoneinfo</c> (IANA time zone), or null.</summary>
    string? TimeZone { get; }

    /// <summary>True only when <c>realm_access.roles</c> contains <c>platform-admin</c>.</summary>
    bool IsPlatformAdmin { get; }
}
