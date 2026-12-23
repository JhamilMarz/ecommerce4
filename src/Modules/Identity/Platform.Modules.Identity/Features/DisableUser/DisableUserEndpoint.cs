using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Web.Problems;

namespace Platform.Modules.Identity.Features.DisableUser;

internal static class DisableUserEndpoint
{
    public static void MapDisableUser(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/identity/users/{id:guid}/disable", HandleAsync)
            .RequirePermission(IdentityPermissions.UsersUpdate);

    private static async Task<IResult> HandleAsync(Guid id, ISender sender, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DisableUserCommand(id), cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.NoContent();
    }
}
