using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Platform.Web.Problems;

/// <summary>Adds the fields every platform error response carries (see docs/errors.md).</summary>
internal static class ProblemDetailsEnricher
{
    public const string TraceIdKey = "traceId";

    public static void Enrich(ProblemDetailsContext context) => Enrich(context.ProblemDetails, context.HttpContext);

    /// <summary>
    /// Sets <c>instance</c> and a W3C <c>traceId</c>. A W3C id already set is kept, so running twice keeps one id;
    /// anything else (the framework default may be the connection-based request id) is replaced.
    /// </summary>
    public static void Enrich(ProblemDetails problem, HttpContext httpContext)
    {
        problem.Instance ??= httpContext.Request.Path.Value;
        if (problem.Extensions.TryGetValue(TraceIdKey, out var existing) && existing is string id && IsW3CId(id))
        {
            return;
        }

        problem.Extensions[TraceIdKey] = CurrentTraceId();
    }

    // 00-<32 hex trace>-<16 hex span>-<2 hex flags>
    private static bool IsW3CId(string id) =>
        id.Length == 55 && id.StartsWith("00-", StringComparison.Ordinal) && id[35] == '-' && id[52] == '-';

    /// <summary>The W3C id of the current request, or a new one without a W3C activity.</summary>
    public static string CurrentTraceId()
    {
        var activity = Activity.Current;
        if (activity is { IdFormat: ActivityIdFormat.W3C, Id: { Length: > 0 } id })
        {
            return id;
        }

        // No W3C activity (pipeline without UsePlatformWeb): still return a valid, non-empty id.
        return $"00-{ActivityTraceId.CreateRandom().ToHexString()}-{ActivitySpanId.CreateRandom().ToHexString()}-00";
    }
}
