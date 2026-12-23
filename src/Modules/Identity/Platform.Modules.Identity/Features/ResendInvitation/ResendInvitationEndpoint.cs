using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Web.Problems;

namespace Platform.Modules.Identity.Features.ResendInvitation;

internal static class ResendInvitationEndpoint
{
    public static void MapResendInvitation(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/identity/users/{id:guid}/invitation", HandleAsync)
            .RequirePermission(IdentityPermissions.UsersInvite);

    private static async Task<IResult> HandleAsync(Guid id, ISender sender, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ResendInvitationCommand(id), cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.NoContent();
    }
}
