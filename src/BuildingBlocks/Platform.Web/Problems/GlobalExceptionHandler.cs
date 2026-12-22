using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Platform.Web.ErrorLog;

namespace Platform.Web.Problems;

/// <summary>
/// Turns exceptions into Problem Details without exposing anything about them, and records unexpected ones in
/// the error log. Requests aborted by the client never get here: the exception handler middleware deals with
/// them without logging an error. Neither do exceptions after the response started
/// (<see cref="StartedResponseExceptionMiddleware"/>).
/// </summary>
internal sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IErrorLog errorLog) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // The framework rejecting a request (thrown in Development only) is a client error, not a failure.
        if (exception is BadHttpRequestException { StatusCode: >= 400 and < 500 } rejected)
        {
            var rejection = PlatformProblems.ForStatus(rejected.StatusCode);
            await UnexpectedProblem.WriteAsync(httpContext, rejection).ConfigureAwait(false);
            return true;
        }

        var problem = UnexpectedProblem.Create(httpContext);
        UnexpectedErrorReport.Write(
            httpContext,
            exception,
            httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint,
            problem.Extensions[ProblemDetailsEnricher.TraceIdKey] as string,
            logger,
            errorLog);
        await UnexpectedProblem.WriteAsync(httpContext, problem).ConfigureAwait(false);
        return true;
    }
}
