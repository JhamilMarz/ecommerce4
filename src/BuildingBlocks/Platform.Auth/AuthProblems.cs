using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;
using Platform.SharedKernel.Results;
using Platform.Web.Problems;

namespace Platform.Auth;

/// <summary>Problem Details of authentication (401) and authorization (403) failures, see docs/errors.md.</summary>
internal static class AuthProblems
{
    private static readonly Result _unauthorized =
        Result.Failure(Error.Unauthorized(GeneralErrorCodes.Unauthorized, "Unauthorized"));

    private static readonly Result _forbidden =
        Result.Failure(Error.Forbidden(GeneralErrorCodes.Forbidden, "Forbidden"));

    public static Task WriteForbiddenAsync(HttpContext httpContext) =>
        _forbidden.ToProblem().ExecuteAsync(httpContext);

    /// <summary>
    /// Replaces the empty 401 of the bearer handler with Problem Details. The handler skips its own response once
    /// this runs, so the <c>WWW-Authenticate</c> header is written here, as the handler writes it.
    /// </summary>
    public static Task WriteChallengeAsync(JwtBearerChallengeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.HandleResponse();
        SecurityLog.LogChallenge(context.HttpContext, context.AuthenticateFailure);
        if (context.Response.HasStarted)
        {
            return Task.CompletedTask;
        }

        context.Response.Headers.Append(HeaderNames.WWWAuthenticate, ChallengeHeader(context));
        return _unauthorized.ToProblem().ExecuteAsync(context.HttpContext);
    }

    // Same value as JwtBearerHandler.HandleChallengeAsync: the scheme, then error, error_description and error_uri.
    private static string ChallengeHeader(JwtBearerChallengeContext context)
    {
        var challenge = context.Options.Challenge;
        if (string.IsNullOrEmpty(context.Error)
            && string.IsNullOrEmpty(context.ErrorDescription)
            && string.IsNullOrEmpty(context.ErrorUri))
        {
            return challenge;
        }

        var builder = new StringBuilder(challenge);
        if (challenge.Contains(' ', StringComparison.Ordinal))
        {
            builder.Append(',');
        }

        var first = true;
        Append(builder, "error", context.Error, ref first);
        Append(builder, "error_description", context.ErrorDescription, ref first);
        Append(builder, "error_uri", context.ErrorUri, ref first);
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, string name, string? value, ref bool first)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        if (!first)
        {
            builder.Append(',');
        }

        builder.Append(' ').Append(name).Append("=\"").Append(value).Append('"');
        first = false;
    }
}
