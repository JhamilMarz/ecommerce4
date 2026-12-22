namespace Platform.Modules.Tenants.Organizations;

/// <summary>
/// The organizations of the identity provider behind the tenants (ADR-0003). Every method throws
/// <see cref="HttpRequestException"/> when the provider does not answer as expected.
/// </summary>
internal interface ITenantOrganizations
{
    /// <summary>
    /// Creates the organization of a tenant, or finds the one that already has the key as its alias.
    /// </summary>
    /// <param name="key">Tenant key: name and alias of the organization.</param>
    /// <param name="name">Tenant name: description of a new organization.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>Id of the organization, which is the tenant id.</returns>
    Task<Guid> EnsureAsync(string key, string name, CancellationToken cancellationToken);

    /// <summary>Enables or disables the organization; changes nothing when it already is as asked.</summary>
    /// <param name="id">Id of the organization.</param>
    /// <param name="enabled">The wanted value.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    Task SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken);
}
