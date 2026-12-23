using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Web.Problems;

namespace Platform.Modules.Identity.Features.InviteUser;

internal static class InviteUserEndpoint
{
    public static void MapInviteUser(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/identity/users", HandleAsync)
            .RequirePermission(IdentityPermissions.UsersInvite);

    private static async Task<IResult> HandleAsync(
        InviteUserCommand command,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.Created($"/api/identity/users/{result.Value.Id}", result.Value);
    }
}
