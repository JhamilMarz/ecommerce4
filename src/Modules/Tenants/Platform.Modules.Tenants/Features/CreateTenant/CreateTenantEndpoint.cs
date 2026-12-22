using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Web.Problems;

namespace Platform.Modules.Tenants.Features.CreateTenant;

internal static class CreateTenantEndpoint
{
    public static void MapCreateTenant(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/tenants", HandleAsync).RequirePlatformAdmin();

    private static async Task<IResult> HandleAsync(
        CreateTenantCommand command,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.Created($"/api/tenants/{result.Value.Id}", result.Value);
    }
}
