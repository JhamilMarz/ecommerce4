using Platform.Modules.Identity.Users;

namespace Platform.Modules.Identity.Tests.Features;

/// <summary>The reads of <see cref="ITenantUsers"/>: records the calls and answers what the test sets.</summary>
internal sealed class StubTenantDirectory : ITenantUsers
{
    public TenantUser? User { get; set; }

    public TenantUserList List { get; set; } = new([], HasMore: false);

    public List<(Guid TenantId, Guid UserId)> Finds { get; } = [];

    public List<(Guid TenantId, string? Search, int Page, int PageSize)> Lists { get; } = [];

    public static TenantUser CreateUser() => new(
        Guid.NewGuid(),
        "ana@acme.test",
        "Ana",
        "Rojas",
        "es",
        "America/La_Paz",
        Enabled: true,
        Pending: false,
        DateTimeOffset.UnixEpoch);

    public Task<TenantUser?> FindAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        Finds.Add((tenantId, userId));
        return Task.FromResult(User);
    }

    public Task<TenantUserList> ListAsync(
        Guid tenantId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        Lists.Add((tenantId, search, page, pageSize));
        return Task.FromResult(List);
    }

    public Task<Guid?> AddAsync(Guid tenantId, NewTenantUser user, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task SendInvitationAsync(Guid userId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
