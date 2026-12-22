using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;
using Platform.Web.ErrorLog;
using Platform.Web.Logging;

namespace Platform.Web.Problems;

/// <summary>Logs an unhandled exception of a request without any message, and records it in the error log.</summary>
internal static partial class UnexpectedErrorReport
{
    // Bounds the log line: an AggregateException can hold any number of exceptions.
    private const int MaxInnerExceptions = 10;

    public static void Write(
        HttpContext httpContext,
        Exception exception,
        Endpoint? endpoint,
        string? traceId,
        ILogger logger,
        IErrorLog errorLog)
    {
        // The route pattern, not the path: paths can carry personal data.
        LogUnhandled(
            logger,
            exception.GetType().FullName,
            InnerTypes(exception),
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
            TraceId = traceId,
            Method = httpContext.Request.Method,
            Path = (httpContext.Request.PathBase + httpContext.Request.Path).Value,
        });
    }

    // Types only, outermost first.
    private static string InnerTypes(Exception exception)
    {
        var types = new List<string?>();
        var pending = new Queue<Exception>();
        pending.Enqueue(exception);
        while (pending.TryDequeue(out var current) && types.Count < MaxInnerExceptions)
        {
            IEnumerable<Exception> children = current is AggregateException aggregate
                ? aggregate.InnerExceptions
                : current.InnerException is { } inner ? [inner] : [];
            foreach (var child in children.Take(MaxInnerExceptions - types.Count))
            {
                types.Add(child.GetType().FullName);
                pending.Enqueue(child);
            }
        }

        return types.Count == 0 ? "none" : string.Join(", ", types);
    }

    // Types and stack only: exception messages can carry personal data, so the exception itself is not passed.
    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Unhandled {ExceptionType} (inner: {InnerExceptionTypes}) on {Method} {Route}, trace {TraceId}, "
            + "stack {StackTrace}")]
    private static partial void LogUnhandled(
        ILogger logger,
        string? exceptionType,
        string innerExceptionTypes,
        string? stackTrace,
        string method,
        string? route,
        string? traceId);
}
