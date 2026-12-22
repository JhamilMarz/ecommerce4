using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Web.Problems;

namespace Platform.Modules.Tenants.Features.GetTenant;

internal static class GetTenantEndpoint
{
    public static void MapGetTenant(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/tenants/{id:guid}", HandleAsync).RequirePlatformAdmin();

    private static async Task<IResult> HandleAsync(
        Guid id,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetTenantQuery(id), cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.Ok(result.Value);
    }
}
