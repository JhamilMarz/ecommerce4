using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Platform.SharedKernel.Results;

namespace Platform.Web.Problems;

/// <summary>Maps a failed <see cref="Result"/> to an RFC 9457 Problem Details response.</summary>
public static class ResultProblemExtensions
{
    private const string TypeBaseUri = "https://errors.platform.local/";

    /// <summary>
    /// Turns a failed <see cref="Result"/> or <see cref="Result{T}"/> into a Problem Details response
    /// with the status of its <see cref="ErrorType"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The result is a success.</exception>
    public static IResult ToProblem(this Result result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.IsSuccess)
        {
            throw new InvalidOperationException("A successful result cannot be turned into a problem.");
        }

        var error = result.Error;
        var problem = new ProblemDetails
        {
            Type = TypeFor(error.Code),
            Title = error.Description,
            Status = StatusFor(error.Type),
        };
        problem.Extensions["code"] = error.Code;
        if (error is ValidationError validation)
        {
            problem.Extensions["errors"] = validation.Errors;
        }

        return new PlatformProblemResult(problem);
    }

    /// <summary>HTTP status for an <see cref="ErrorType"/>, as in docs/errors.md.</summary>
    private static int StatusFor(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.BusinessRule => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status500InternalServerError,
    };

    /// <summary><c>TENANT.KEY_TAKEN</c> → <c>https://errors.platform.local/tenant/key-taken</c>.</summary>
    private static string TypeFor(string code) =>
        TypeBaseUri + code.ToLowerInvariant().Replace('.', '/').Replace('_', '-');
}
