using Microsoft.AspNetCore.Http;

namespace Platform.Web.Problems;

/// <summary>
/// Writes the public 500 <c>GENERAL.UNEXPECTED</c> Problem Details (see docs/errors.md), with <c>type</c>,
/// <c>instance</c> and <c>traceId</c>, exactly as the global exception handler does. For middleware of other
/// building blocks that catch a failure themselves; recording it in the error log stays their job.
/// </summary>
public static class UnexpectedProblem
{
    public static Task WriteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var problem = PlatformProblems.ForStatus(StatusCodes.Status500InternalServerError);
        ProblemDetailsEnricher.Enrich(problem, httpContext);
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return new PlatformProblemResult(problem).ExecuteAsync(httpContext);
    }
}
