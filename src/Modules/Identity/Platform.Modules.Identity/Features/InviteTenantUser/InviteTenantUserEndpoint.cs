using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Identity.Features.InviteUser;
using Platform.Web.Problems;

namespace Platform.Modules.Identity.Features.InviteTenantUser;

internal static class InviteTenantUserEndpoint
{
    public static void MapInviteTenantUser(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/identity/tenants/{tenantId:guid}/users", HandleAsync)
            .RequirePlatformAdmin();

    // The body is the one of InviteUser; the tenant comes only from the route.
    private static async Task<IResult> HandleAsync(
        Guid tenantId,
        InviteUserCommand body,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var command = new InviteTenantUserCommand(
            tenantId,
            body.Email,
            body.FirstName,
            body.LastName,
            body.Locale,
            body.TimeZone);
        var result = await sender.Send(command, cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.Created($"/api/identity/users/{result.Value.Id}", result.Value);
    }
}
