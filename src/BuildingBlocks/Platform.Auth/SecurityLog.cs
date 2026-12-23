using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Auth;

/// <summary>
/// Security entries of 401 and 403 (ASVS V16.3). They hold the failure type, the route template and the user and
/// tenant ids: never a token, another claim value, a concrete path or an exception message.
/// </summary>
internal static partial class SecurityLog
{
    public const string Category = "Platform.Auth.Security";

    public const string NotAccessToken = "Not an access token";

    public const string InvalidSubject = "Invalid subject";

    private const string MissingToken = "MissingToken";

    /// <summary>
    /// Logs the token the bearer handler refused, on anonymous endpoints too. The handler authenticates once per
    /// request, so this reads its cached result and validates nothing again.
    /// </summary>
    public static async Task LogRejectedTokenAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            return;
        }

        var result = await context.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme).ConfigureAwait(false);
        if (result.Failure is { } failure)
        {
            LogUnauthorized(Logger(context), FailureType(failure), Route(context));
        }
    }

    /// <summary>Logs a 401 without a token; a refused token already has its entry.</summary>
    public static void LogChallenge(HttpContext context, Exception? failure)
    {
        if (failure is null)
        {
            LogUnauthorized(Logger(context), MissingToken, Route(context));
        }
    }

    public static void LogForbidden(HttpContext context)
    {
        var user = context.RequestServices.GetRequiredService<ICurrentUser>();
        LogDenied(Logger(context), user.UserId, user.Tenant?.Id, Route(context));
    }

    // Library messages can quote the token or its claims: only our own two are safe to write.
    private static string FailureType(Exception failure) =>
        failure.Message is NotAccessToken or InvalidSubject ? failure.Message : failure.GetType().Name;

    private static string? Route(HttpContext context) =>
        (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;

    private static ILogger Logger(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Category);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Authentication failed: {FailureType} on route {Route}")]
    private static partial void LogUnauthorized(ILogger logger, string failureType, string? route);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Access denied to user {UserId} of tenant {TenantId} on route {Route}")]
    private static partial void LogDenied(ILogger logger, Guid userId, Guid? tenantId, string? route);
}
