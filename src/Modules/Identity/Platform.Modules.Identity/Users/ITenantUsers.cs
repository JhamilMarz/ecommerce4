namespace Platform.Modules.Identity.Users;

/// <summary>
/// The users of a tenant in the identity provider (ADR-0015). Every method throws
/// <see cref="HttpRequestException"/> when the provider does not answer as expected.
/// </summary>
internal interface ITenantUsers
{
    /// <summary>Reads one user of a tenant: the isolation check of every operation on one user.</summary>
    /// <param name="tenantId">Tenant of the caller.</param>
    /// <param name="userId">Id of the user.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The user, or null when the tenant has no user with that id.</returns>
    Task<TenantUser?> FindAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Reads one page of the users of a tenant.</summary>
    /// <param name="tenantId">Tenant of the caller.</param>
    /// <param name="search">Part of the username, email or names, in any case; null or blank for all.</param>
    /// <param name="page">Page number, from 1.</param>
    /// <param name="pageSize">Users per page, from 1.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task<TenantUserList> ListAsync(
        Guid tenantId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

/// <summary>A user of a tenant. Holds personal data: never log it.</summary>
/// <param name="Id">User id, the claim <c>sub</c>.</param>
/// <param name="Email">Email, or null.</param>
/// <param name="FirstName">First name, or null.</param>
/// <param name="LastName">Last name, or null.</param>
/// <param name="Locale">Language, or null.</param>
/// <param name="TimeZone">Time zone as stored; the user may edit it, so it is not validated.</param>
/// <param name="Enabled">Whether the user can sign in.</param>
/// <param name="Pending">Whether the user still has to set a credential.</param>
/// <param name="CreatedAt">Creation time, UTC.</param>
internal sealed record TenantUser(
    Guid Id,
    string? Email,
    string? FirstName,
    string? LastName,
    string? Locale,
    string? TimeZone,
    bool Enabled,
    bool Pending,
    DateTimeOffset CreatedAt);

/// <summary>One page of users. There is no total (ADR-0015).</summary>
/// <param name="Items">Users of the page.</param>
/// <param name="HasMore">Whether there is a next page.</param>
internal sealed record TenantUserList(IReadOnlyList<TenantUser> Items, bool HasMore);
