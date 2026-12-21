using Microsoft.AspNetCore.Http;

namespace Platform.Web.Logging;

/// <summary>Ids of who makes a request. Ids only: never keys, locale or other claim values.</summary>
/// <param name="TenantId">Tenant of the user, null when anonymous or without tenant.</param>
/// <param name="UserId">User, null when anonymous.</param>
internal readonly record struct RequestIdentity(Guid? TenantId, Guid? UserId);

/// <summary>
/// Extension point implemented by <c>Platform.Auth</c>, which this assembly cannot reference. Without an
/// implementation registered, requests carry no identity.
/// </summary>
internal interface IRequestIdentitySource
{
    RequestIdentity Get(HttpContext context);
}
