using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Platform.Web.Logging;

namespace Platform.Auth;

/// <summary>Gives <c>Platform.Web</c> the tenant and user ids of the request, for log scopes and the error log.</summary>
internal sealed class CurrentUserIdentitySource : IRequestIdentitySource
{
    public RequestIdentity Get(HttpContext context)
    {
        var user = context.RequestServices.GetRequiredService<ICurrentUser>();
        if (!user.IsAuthenticated)
        {
            return default;
        }

        return new RequestIdentity(user.Tenant?.Id, user.UserId);
    }
}
