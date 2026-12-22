using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Web.Problems;

namespace Platform.Modules.Tenants.Features.ListTenants;

internal static class ListTenantsEndpoint
{
    public static void MapListTenants(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/tenants", HandleAsync).RequirePlatformAdmin();

    private static async Task<IResult> HandleAsync(
        [AsParameters] ListTenantsQuery query,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(query, cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.Ok(result.Value);
    }
}
