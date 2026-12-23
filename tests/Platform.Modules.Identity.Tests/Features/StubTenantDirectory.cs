using Platform.Modules.Identity.Users;

namespace Platform.Modules.Identity.Tests.Features;

/// <summary><see cref="ITenantUsers"/> without new users: records the calls and answers what the test sets.</summary>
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

    /// <summary>Changes of users, in order.</summary>
    public List<(string Call, Guid UserId, CancellationToken Cancellation)> Writes { get; } = [];

    /// <summary>While set, ending the sessions fails.</summary>
    public Exception? SessionsFailure { get; set; }

    /// <summary>Data sent to update users, in order.</summary>
    public List<(Guid UserId, TenantUserProfile Profile)> Updates { get; } = [];

    public Task UpdateAsync(Guid userId, TenantUserProfile profile, CancellationToken cancellationToken)
    {
        Updates.Add((userId, profile));
        return Task.CompletedTask;
    }

    public Task SetEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken)
    {
        Writes.Add((enabled ? "enable" : "disable", userId, cancellationToken));
        return Task.CompletedTask;
    }

    public Task EndSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        Writes.Add(("logout", userId, cancellationToken));
        return SessionsFailure is null ? Task.CompletedTask : Task.FromException(SessionsFailure);
    }

    public Task<Guid?> AddAsync(Guid tenantId, NewTenantUser user, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<bool?> IsTenantActiveAsync(Guid tenantId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <summary>Users an invitation was sent to, in order.</summary>
    public List<Guid> Invited { get; } = [];

    /// <summary>While set, sending an invitation fails.</summary>
    public Exception? EmailFailure { get; set; }

    public Task SendInvitationAsync(Guid userId, CancellationToken cancellationToken)
    {
        Invited.Add(userId);
        return EmailFailure is null ? Task.CompletedTask : Task.FromException(EmailFailure);
    }
}
