namespace Platform.Keycloak;

/// <summary>Settings of the section <c>Platform:Keycloak</c>. All values are required.</summary>
public sealed class PlatformKeycloakOptions
{
    /// <summary>Configuration section of these options.</summary>
    public const string SectionName = "Platform:Keycloak";

    /// <summary>
    /// URL of Keycloak as this service reaches it, usually on the internal network, including the relative path
    /// if Keycloak has one, for example <c>http://keycloak:8080/auth</c>.
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>Realm to administer and to get the token from.</summary>
    public string? Realm { get; set; }

    /// <summary>Client with a service account that calls the Admin API.</summary>
    public string? ClientId { get; set; }

    /// <summary>Secret of the client. Never committed or logged.</summary>
    public string? ClientSecret { get; set; }
}
