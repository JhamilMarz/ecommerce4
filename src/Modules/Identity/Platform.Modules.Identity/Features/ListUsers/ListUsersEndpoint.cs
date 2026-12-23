using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Web.Problems;

namespace Platform.Modules.Identity.Features.ListUsers;

internal static class ListUsersEndpoint
{
    public static void MapListUsers(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/identity/users", HandleAsync)
            .RequirePermission(IdentityPermissions.UsersRead);

    private static async Task<IResult> HandleAsync(
        [AsParameters] ListUsersQuery query,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(query, cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.Ok(result.Value);
    }
}
