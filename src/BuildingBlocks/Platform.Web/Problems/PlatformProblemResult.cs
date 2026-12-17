using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Platform.Web.Problems;

/// <summary>
/// Adds <c>instance</c> and <c>traceId</c> before the built-in Problem Details writing, so they are present
/// even when <see cref="IProblemDetailsService"/> declines to write (for example, <c>Accept: text/html</c>).
/// </summary>
internal sealed class PlatformProblemResult(ProblemDetails problem)
    : IResult, IStatusCodeHttpResult, IContentTypeHttpResult, IValueHttpResult, IValueHttpResult<ProblemDetails>
{
    public ProblemDetails ProblemDetails { get; } = problem;

    public int? StatusCode => ProblemDetails.Status;

    public string ContentType => "application/problem+json";

    object? IValueHttpResult.Value => ProblemDetails;

    ProblemDetails? IValueHttpResult<ProblemDetails>.Value => ProblemDetails;

    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ProblemDetailsEnricher.Enrich(ProblemDetails, httpContext);
        return TypedResults.Problem(ProblemDetails).ExecuteAsync(httpContext);
    }
}
