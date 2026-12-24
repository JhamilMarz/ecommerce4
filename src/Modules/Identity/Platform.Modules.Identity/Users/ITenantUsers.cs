namespace Platform.Modules.Identity.Users;

/// <summary>
/// The users of a tenant in the identity provider (ADR-0015). Every method throws
/// <see cref="HttpRequestException"/> when the provider does not answer as expected.
/// </summary>
internal interface ITenantUsers
{
    /// <summary>Reads whether a tenant exists and is not suspended.</summary>
    /// <param name="tenantId">Tenant id, also the organization id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when there is no such tenant, false when it is suspended.</returns>
    Task<bool?> IsTenantActiveAsync(Guid tenantId, CancellationToken cancellationToken);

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

    /// <summary>
    /// Creates a pending user (no credential yet) in a tenant. When it throws before the user starts to join the
    /// tenant, the user may stay without a tenant; the next call with this email completes it, for any tenant. A
    /// failure from the join on has no such guarantee.
    /// </summary>
    /// <param name="tenantId">Tenant of the caller.</param>
    /// <param name="user">Data of the user.</param>
    /// <param name="cancellationToken">Cancels the call until the user starts to join the tenant.</param>
    /// <returns>Id of the user, or null when the email belongs to a user that this call must not touch.</returns>
    Task<Guid?> AddAsync(Guid tenantId, NewTenantUser user, CancellationToken cancellationToken);

    /// <summary>
    /// Emails a pending user the link to set a credential and verify the address. The caller has checked that the
    /// user belongs to its tenant.
    /// </summary>
    /// <param name="userId">Id of the user.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task SendInvitationAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the names, language and time zone of a user; everything else stays. The caller has checked that the
    /// user belongs to its tenant.
    /// </summary>
    /// <param name="userId">Id of the user.</param>
    /// <param name="profile">The new values.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task UpdateAsync(Guid userId, TenantUserProfile profile, CancellationToken cancellationToken);

    /// <summary>
    /// Lets a user sign in and refresh tokens, or stops it. The sessions stay: see <see cref="EndSessionsAsync"/>.
    /// The caller has checked that the user belongs to its tenant.
    /// </summary>
    /// <param name="userId">Id of the user.</param>
    /// <param name="enabled">Whether the user can sign in.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task SetEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken);

    /// <summary>
    /// Ends every session of a user, so its refresh tokens stop working. The caller has checked that the user
    /// belongs to its tenant.
    /// </summary>
    /// <param name="userId">Id of the user.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task EndSessionsAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Validated data of a user to create. Holds personal data: never log it.</summary>
/// <param name="Email">Email, also the username.</param>
/// <param name="FirstName">First name.</param>
/// <param name="LastName">Last name.</param>
/// <param name="Locale">Language.</param>
/// <param name="TimeZone">Time zone, an IANA id.</param>
internal sealed record NewTenantUser(
    string Email,
    string FirstName,
    string LastName,
    string Locale,
    string TimeZone);

/// <summary>Validated data of a user that can change. Holds personal data: never log it.</summary>
/// <param name="FirstName">First name.</param>
/// <param name="LastName">Last name.</param>
/// <param name="Locale">Language.</param>
/// <param name="TimeZone">Time zone, an IANA id.</param>
internal sealed record TenantUserProfile(string FirstName, string LastName, string Locale, string TimeZone);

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
