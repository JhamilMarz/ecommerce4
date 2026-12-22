using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;
using Platform.Modules.Tenants.Domain;
using Platform.Web.Problems;

namespace Platform.Modules.Tenants.Features.UpdateTenantSettings;

internal static class UpdateTenantSettingsEndpoint
{
    public static void MapUpdateTenantSettings(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPut("/api/tenants/current/settings", HandleAsync)
            .RequirePermission(TenantsPermissions.SettingsUpdate);

    private static async Task<IResult> HandleAsync(
        UpdateTenantSettingsCommand command,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);

        return result.IsFailure
            ? result.ToProblem()
            : TypedResults.NoContent();
    }
}
