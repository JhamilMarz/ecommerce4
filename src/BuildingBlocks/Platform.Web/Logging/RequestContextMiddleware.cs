using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Platform.Web.Logging;

/// <summary>
/// First middleware of the pipeline: guarantees a W3C activity per request, so every response can carry a
/// traceId, and opens the <c>Service</c> log scope, so every later log has it.
/// </summary>
internal sealed class RequestContextMiddleware(
    RequestDelegate next,
    PlatformService service,
    ILogger<RequestContextMiddleware> logger)
{
    private const string ActivityName = "Platform.Web.Request";

    public async Task InvokeAsync(HttpContext context)
    {
        using var scope = service.BeginLogScope(logger);
        if (Activity.Current is not null)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        using var activity = new Activity(ActivityName);
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();
        await next(context).ConfigureAwait(false);
    }
}
