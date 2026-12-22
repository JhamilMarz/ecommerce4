namespace Platform.Keycloak;

internal static class KeycloakUrls
{
    public static Uri AdminBase(PlatformKeycloakOptions options) =>
        new($"{Root(options)}/admin/realms/{Realm(options)}/");

    public static Uri Token(PlatformKeycloakOptions options) =>
        new($"{Root(options)}/realms/{Realm(options)}/protocol/openid-connect/token");

    private static string Root(PlatformKeycloakOptions options) => options.BaseUrl!.TrimEnd('/');

    private static string Realm(PlatformKeycloakOptions options) => Uri.EscapeDataString(options.Realm!);
}
