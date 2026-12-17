using Microsoft.AspNetCore.Http;
using Platform.SharedKernel.Results;

namespace Platform.Web.Problems;

/// <summary>Maps a failed <see cref="Result"/> to an RFC 9457 Problem Details response.</summary>
public static class ResultProblemExtensions
{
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
        var problem = PlatformProblems.Create(error.Code, error.Description, StatusFor(error.Type));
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
}
