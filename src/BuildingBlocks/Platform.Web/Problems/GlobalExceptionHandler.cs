using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Platform.Web.Problems;

/// <summary>
/// Turns exceptions into Problem Details without exposing anything about them. Requests aborted by the
/// client never get here: the exception handler middleware deals with them without logging an error.
/// </summary>
internal sealed partial class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // The framework rejecting a request (thrown in Development only) is a client error, not a failure.
        var rejected = exception is BadHttpRequestException { StatusCode: >= 400 and < 500 };
        var status = rejected
            ? ((BadHttpRequestException)exception).StatusCode
            : StatusCodes.Status500InternalServerError;

        var problem = PlatformProblems.ForStatus(status);
        ProblemDetailsEnricher.Enrich(problem, httpContext);

        if (!rejected)
        {
            // The route pattern, not the path: paths can carry personal data.
            var endpoint = httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint;
            LogUnhandled(
                logger,
                exception,
                httpContext.Request.Method,
                (endpoint as RouteEndpoint)?.RoutePattern.RawText,
                problem.Extensions[ProblemDetailsEnricher.TraceIdKey]);
        }

        httpContext.Response.StatusCode = status;
        await new PlatformProblemResult(problem).ExecuteAsync(httpContext).ConfigureAwait(false);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception on {Method} {Route}, trace {TraceId}")]
    private static partial void LogUnhandled(
        ILogger logger,
        Exception exception,
        string method,
        string? route,
        object? traceId);
}
