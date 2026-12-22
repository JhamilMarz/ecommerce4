using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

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

        return WriteAsync(httpContext, Create(httpContext));
    }

    /// <summary>The 500 body, with its <c>traceId</c> already set.</summary>
    internal static ProblemDetails Create(HttpContext httpContext)
    {
        var problem = PlatformProblems.ForStatus(StatusCodes.Status500InternalServerError);
        ProblemDetailsEnricher.Enrich(problem, httpContext);
        return problem;
    }

    /// <summary>Sends <paramref name="problem"/> with its own status.</summary>
    internal static Task WriteAsync(HttpContext httpContext, ProblemDetails problem)
    {
        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        return new PlatformProblemResult(problem).ExecuteAsync(httpContext);
    }
}
