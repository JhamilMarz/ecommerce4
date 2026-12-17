using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Web.Logging;

/// <summary>Opens the request log scope and reports slow requests. Nothing is logged for the rest.</summary>
internal sealed partial class RequestLoggingMiddleware(
    RequestDelegate next,
    PlatformService service,
    TimeProvider time,
    IOptions<RequestLoggingOptions> options,
    ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        using var scope = service.BeginLogScope(logger);
        var started = time.GetTimestamp();
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            var elapsed = time.GetElapsedTime(started);
            if (elapsed > options.Value.SlowRequestThreshold)
            {
                // The exception handler clears the endpoint, so fall back to the one it recorded.
                var endpoint = context.GetEndpoint() ?? context.Features.Get<IExceptionHandlerFeature>()?.Endpoint;

                // The route pattern, never the path or query string: they can carry personal data.
                LogSlowRequest(
                    logger,
                    context.Request.Method,
                    (endpoint as RouteEndpoint)?.RoutePattern.RawText,
                    context.Response.StatusCode,
                    (long)elapsed.TotalMilliseconds);
            }
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Slow request {Method} {Route} responded {StatusCode} in {ElapsedMilliseconds} ms")]
    private static partial void LogSlowRequest(
        ILogger logger,
        string method,
        string? route,
        int statusCode,
        long elapsedMilliseconds);
}
