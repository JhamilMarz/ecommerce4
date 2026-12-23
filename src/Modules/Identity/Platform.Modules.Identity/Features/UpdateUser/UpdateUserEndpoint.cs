using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Web.Problems;

namespace Platform.Modules.Identity.Features.UpdateUser;

internal static class UpdateUserEndpoint
{
    public static void MapUpdateUser(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPut("/api/identity/users/{id:guid}", HandleAsync)
            .RequirePermission(IdentityPermissions.UsersUpdate);

    private static async Task<IResult> HandleAsync(
        Guid id,
        UpdateUserRequest request,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var command = new UpdateUserCommand(
            id,
            request.FirstName,
            request.LastName,
            request.Locale,
            request.TimeZone);
        var result = await sender.Send(command, cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.NoContent();
    }

    // No id and no email: the route names the user, and the email does not change.
    private sealed record UpdateUserRequest(string FirstName, string LastName, string Locale, string TimeZone);
}
