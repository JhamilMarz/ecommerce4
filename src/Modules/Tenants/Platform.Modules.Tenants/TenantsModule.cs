using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Keycloak;
using Platform.Modules.Tenants.Organizations;
using Platform.Modules.Tenants.Persistence;
using Platform.Persistence;
using Platform.Web.Modules;

namespace Platform.Modules.Tenants;

/// <summary>Entry point of the Tenants module: tenant lifecycle and settings.</summary>
public sealed class TenantsModule : IModule
{
    /// <inheritdoc />
    public string Name => "Tenants";

    /// <inheritdoc />
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<TenantsDbContext>(configuration, TenantsDbContext.Schema);

        services.AddKeycloakAdminClient<KeycloakTenantOrganizations>();
        services.AddTransient<ITenantOrganizations>(
            static provider => provider.GetRequiredService<KeycloakTenantOrganizations>());
    }

    /// <inheritdoc />
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // No endpoints yet.
    }
}
