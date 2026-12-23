using Platform.Auth;

namespace Platform.Modules.Identity.Tests.Features;

/// <summary>A tenant user; null: a user without a tenant.</summary>
internal sealed class StubCurrentUser(Guid? tenantId) : ICurrentUser
{
    public bool IsAuthenticated => true;

    public Guid UserId { get; } = Guid.NewGuid();

    public CurrentTenant? Tenant => tenantId is { } id ? new CurrentTenant("acme", id) : null;

    public IReadOnlyList<Guid> RoleIds => [];

    public string? Locale => null;

    public string? TimeZone => null;

    public bool IsPlatformAdmin => false;
}
