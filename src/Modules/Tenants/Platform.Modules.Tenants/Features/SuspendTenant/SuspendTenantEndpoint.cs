using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Web.Problems;

namespace Platform.Modules.Tenants.Features.SuspendTenant;

internal static class SuspendTenantEndpoint
{
    public static void MapSuspendTenant(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/tenants/{id:guid}/suspend", HandleAsync).RequirePlatformAdmin();

    private static async Task<IResult> HandleAsync(
        Guid id,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new SuspendTenantCommand(id), cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.NoContent();
    }
}
