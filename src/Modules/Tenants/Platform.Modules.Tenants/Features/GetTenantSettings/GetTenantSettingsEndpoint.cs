using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Tenants.Domain;
using Platform.Web.Problems;

namespace Platform.Modules.Tenants.Features.GetTenantSettings;

internal static class GetTenantSettingsEndpoint
{
    public static void MapGetTenantSettings(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/tenants/current/settings", HandleAsync)
            .RequirePermission(TenantsPermissions.SettingsRead);

    private static async Task<IResult> HandleAsync(ISender sender, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetTenantSettingsQuery(), cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.Ok(result.Value);
    }
}
