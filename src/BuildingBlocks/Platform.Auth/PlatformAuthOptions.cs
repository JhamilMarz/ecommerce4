namespace Platform.Auth;

/// <summary>Settings of the section <c>Platform:Auth</c>. Both values are required; they are not secrets.</summary>
public sealed class PlatformAuthOptions
{
    /// <summary>Configuration section of these options.</summary>
    public const string SectionName = "Platform:Auth";

    /// <summary>
    /// Realm URL of the token issuer, for example <c>https://example.com/auth/realms/platform</c>. Metadata and
    /// signing keys are read from it; it must use HTTPS outside <c>Development</c>.
    /// </summary>
    public string? Authority { get; set; }

    /// <summary>Audience every access token must carry, for example <c>platform-api</c>.</summary>
    public string? Audience { get; set; }

    /// <summary>How long the role → permissions map of a tenant stays cached. Default 5 minutes; must be positive.</summary>
    public TimeSpan PermissionCacheTtl { get; set; } = TimeSpan.FromMinutes(5);
}
