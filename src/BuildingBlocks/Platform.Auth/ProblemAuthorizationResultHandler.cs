using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;

namespace Platform.Auth;

/// <summary>
/// Keeps the default behavior (challenge, forbid, next) and gives every denied authorization a 403 Problem Details,
/// whatever policy or requirement denied it.
/// </summary>
internal sealed class ProblemAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Forbidden)
        {
            SecurityLog.LogForbidden(context);
        }

        await _default.HandleAsync(next, context, policy, authorizeResult).ConfigureAwait(false);

        // Forbid only sets the status; the body is written here.
        if (authorizeResult.Forbidden && !context.Response.HasStarted)
        {
            await AuthProblems.WriteForbiddenAsync(context).ConfigureAwait(false);
        }
    }
}
