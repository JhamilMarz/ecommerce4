namespace Platform.Modules.Identity.Users;

/// <summary>Settings of the section <c>Platform:Identity</c>, checked at startup.</summary>
internal sealed class PlatformIdentityOptions
{
    /// <summary>Configuration section of these options.</summary>
    public const string SectionName = "Platform:Identity";

    /// <summary>Client of the realm that the invited user continues to. Required.</summary>
    public string? InvitationClientId { get; set; }

    /// <summary>
    /// Where the link of the email ends, a valid redirect URI of <see cref="InvitationClientId"/>. Required.
    /// </summary>
    public string? InvitationRedirectUri { get; set; }

    /// <summary>How long the link of the email works.</summary>
    public TimeSpan InvitationLifetime { get; set; } = TimeSpan.FromHours(24);
}
