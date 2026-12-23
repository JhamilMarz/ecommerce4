using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Web.Problems;

namespace Platform.Modules.Identity.Features.GetUser;

internal static class GetUserEndpoint
{
    public static void MapGetUser(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/identity/users/{id:guid}", HandleAsync)
            .RequirePermission(IdentityPermissions.UsersRead);

    private static async Task<IResult> HandleAsync(Guid id, ISender sender, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetUserQuery(id), cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.Ok(result.Value);
    }
}
