using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Keycloak;
using Platform.Modules.Identity.Users;
using Platform.Web.Modules;

namespace Platform.Modules.Identity;

/// <summary>Entry point of the Identity module: the users of the tenants.</summary>
public sealed class IdentityModule : IModule
{
    /// <inheritdoc />
    public string Name => "Identity";

    /// <inheritdoc />
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddKeycloakAdminClient<KeycloakTenantUsers>();
        services.AddTransient<ITenantUsers>(
            static provider => provider.GetRequiredService<KeycloakTenantUsers>());
    }

    /// <inheritdoc />
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // No endpoints yet.
    }
}
