using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Platform.Web.ErrorLog;

namespace Platform.Web.Problems;

/// <summary>
/// Handles exceptions thrown after the response started, when <see cref="GlobalExceptionHandler"/> can no longer
/// answer. Left to the framework and the server, they would be logged with their message.
/// </summary>
internal sealed class StartedResponseExceptionMiddleware(
    RequestDelegate next,
    ILogger<StartedResponseExceptionMiddleware> logger,
    IErrorLog errorLog)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context).ConfigureAwait(false);
        }
        catch (Exception exception) when (context.Response.HasStarted && !IsClientAbort(context, exception))
        {
            // A request the framework rejects is a client error, not a failure.
            if (exception is not BadHttpRequestException { StatusCode: >= 400 and < 500 })
            {
                UnexpectedErrorReport.Write(
                    context,
                    exception,
                    context.GetEndpoint(),
                    ProblemDetailsEnricher.CurrentTraceId(),
                    logger,
                    errorLog);
            }

            // The client must see a broken response, not a complete one.
            context.Abort();
        }
    }

    // The exception handler middleware deals with these without logging an error.
    private static bool IsClientAbort(HttpContext context, Exception exception) =>
        exception is OperationCanceledException or IOException && context.RequestAborted.IsCancellationRequested;
}
