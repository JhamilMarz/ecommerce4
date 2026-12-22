using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;
using Platform.Web.ErrorLog;
using Platform.Web.Logging;

namespace Platform.Web.Problems;

/// <summary>
/// Turns exceptions into Problem Details without exposing anything about them, and records unexpected ones in
/// the error log. Requests aborted by the client never get here: the exception handler middleware deals with
/// them without logging an error.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IErrorLog errorLog) : IExceptionHandler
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
            var traceId = problem.Extensions[ProblemDetailsEnricher.TraceIdKey];

            // The route pattern, not the path: paths can carry personal data.
            var endpoint = httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint;
            LogUnhandled(
                logger,
                exception.GetType().FullName,
                exception.StackTrace,
                httpContext.Request.Method,
                (endpoint as RouteEndpoint)?.RoutePattern.RawText,
                traceId);

            // The error log is access-controlled support data (see docs/errors.md), so it keeps the path.
            var identity = httpContext.RequestServices.GetService<IRequestIdentitySource>()?.Get(httpContext) ?? default;
            errorLog.Record(new UnexpectedError(GeneralErrorCodes.Unexpected, exception)
            {
                TenantId = identity.TenantId,
                UserId = identity.UserId,
                TraceId = traceId as string,
                Method = httpContext.Request.Method,
                Path = (httpContext.Request.PathBase + httpContext.Request.Path).Value,
            });
        }

        httpContext.Response.StatusCode = status;
        await new PlatformProblemResult(problem).ExecuteAsync(httpContext).ConfigureAwait(false);
        return true;
    }

    // Type and stack only: exception messages can carry personal data, so the exception itself is not passed.
    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Unhandled {ExceptionType} on {Method} {Route}, trace {TraceId}, stack {StackTrace}")]
    private static partial void LogUnhandled(
        ILogger logger,
        string? exceptionType,
        string? stackTrace,
        string method,
        string? route,
        object? traceId);
}
