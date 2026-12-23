namespace Platform.Auth;

/// <summary>
/// Endpoint metadata that says the endpoint declares who may call it. Added only by
/// <see cref="RequirePermissionExtensions"/>, so a check can find endpoints that rely on the fallback policy.
/// It does not enforce anything.
/// </summary>
public sealed class AccessDeclarationMetadata
{
    private AccessDeclarationMetadata()
    {
    }

    internal static AccessDeclarationMetadata Instance { get; } = new();
}
