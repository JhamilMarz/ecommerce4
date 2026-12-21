using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Web.Logging;

/// <summary>Adds <c>TenantId</c> and <c>UserId</c> to the log scope, for what runs after authentication.</summary>
internal sealed class RequestIdentityMiddleware(RequestDelegate next, ILogger<RequestIdentityMiddleware> logger)
{
    public const string TenantIdKey = "TenantId";
    public const string UserIdKey = "UserId";

    public async Task InvokeAsync(HttpContext context)
    {
        var source = context.RequestServices.GetService<IRequestIdentitySource>();
        var identity = source?.Get(context) ?? default;

        var state = new List<KeyValuePair<string, object?>>(2);
        if (identity.TenantId is { } tenantId)
        {
            state.Add(new(TenantIdKey, tenantId));
        }

        if (identity.UserId is { } userId)
        {
            state.Add(new(UserIdKey, userId));
        }

        if (state.Count == 0)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        using var scope = logger.BeginScope(state);
        await next(context).ConfigureAwait(false);
    }
}

internal static class RequestIdentityExtensions
{
    /// <summary>Call after authentication. Does nothing for requests without identity.</summary>
    public static IApplicationBuilder UseRequestIdentityScope(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<RequestIdentityMiddleware>();
    }
}
