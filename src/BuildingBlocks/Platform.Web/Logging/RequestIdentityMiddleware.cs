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
        using var scope = logger.BeginRequestIdentityScope(context);
        await next(context).ConfigureAwait(false);
    }
}

internal static class RequestIdentityExtensions
{
    /// <summary>
    /// Opens the <c>TenantId</c>/<c>UserId</c> log scope of the request; null when it has no identity. For logs
    /// written outside <see cref="RequestIdentityMiddleware"/>.
    /// </summary>
    public static IDisposable? BeginRequestIdentityScope(this ILogger logger, HttpContext context)
    {
        var source = context.RequestServices.GetService<IRequestIdentitySource>();
        var identity = source?.Get(context) ?? default;

        var state = new List<KeyValuePair<string, object?>>(2);
        if (identity.TenantId is { } tenantId)
        {
            state.Add(new(RequestIdentityMiddleware.TenantIdKey, tenantId));
        }

        if (identity.UserId is { } userId)
        {
            state.Add(new(RequestIdentityMiddleware.UserIdKey, userId));
        }

        return state.Count == 0 ? null : logger.BeginScope(state);
    }

    /// <summary>Call after authentication. Does nothing for requests without identity.</summary>
    public static IApplicationBuilder UseRequestIdentityScope(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<RequestIdentityMiddleware>();
    }
}
