using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Platform.SharedKernel.Results;

namespace Platform.Web.Problems;

/// <summary>Builds the platform Problem Details (see docs/errors.md).</summary>
internal static class PlatformProblems
{
    private const string TypeBaseUri = "https://errors.platform.local/";

    /// <summary><c>TENANT.KEY_TAKEN</c> → type <c>https://errors.platform.local/tenant/key-taken</c>.</summary>
    public static ProblemDetails Create(string code, string title, int status)
    {
        var problem = new ProblemDetails
        {
            Type = TypeBaseUri + code.ToLowerInvariant().Replace('.', '/').Replace('_', '-'),
            Title = title,
            Status = status,
        };
        problem.Extensions["code"] = code;
        return problem;
    }

    /// <summary>
    /// Problem for an error that does not come from a <see cref="Result"/>: the generic code of the status.
    /// A 4xx without its own code is a validation problem; a 5xx is unexpected. The status is kept.
    /// </summary>
    public static ProblemDetails ForStatus(int status)
    {
        var (code, title) = status switch
        {
            StatusCodes.Status401Unauthorized => (GeneralErrorCodes.Unauthorized, "Unauthorized"),
            StatusCodes.Status403Forbidden => (GeneralErrorCodes.Forbidden, "Forbidden"),
            StatusCodes.Status404NotFound => (GeneralErrorCodes.NotFound, "Not found"),
            StatusCodes.Status405MethodNotAllowed => (GeneralErrorCodes.MethodNotAllowed, "Method not allowed"),
            StatusCodes.Status409Conflict => (GeneralErrorCodes.Conflict, "Conflict"),
            StatusCodes.Status415UnsupportedMediaType => (GeneralErrorCodes.UnsupportedMediaType, "Unsupported media type"),
            StatusCodes.Status429TooManyRequests => (GeneralErrorCodes.RateLimited, "Too many requests"),
            >= StatusCodes.Status500InternalServerError => (GeneralErrorCodes.Unexpected, "Unexpected error"),
            _ => (GeneralErrorCodes.Validation, "Invalid request"),
        };

        return Create(code, title, status);
    }
}
