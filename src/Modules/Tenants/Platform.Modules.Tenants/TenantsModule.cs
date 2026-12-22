using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Keycloak;
using Platform.Modules.Tenants.Features.ActivateTenant;
using Platform.Modules.Tenants.Features.CreateTenant;
using Platform.Modules.Tenants.Features.GetTenant;
using Platform.Modules.Tenants.Features.GetTenantSettings;
using Platform.Modules.Tenants.Features.ListTenants;
using Platform.Modules.Tenants.Features.SuspendTenant;
using Platform.Modules.Tenants.Features.UpdateTenantSettings;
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

        // One line per validator; without it the pipeline skips the validation. Mediator registers the handlers.
        services.AddScoped<IValidator<CreateTenantCommand>, CreateTenantValidator>();
        services.AddScoped<IValidator<ListTenantsQuery>, ListTenantsValidator>();
        services.AddScoped<IValidator<UpdateTenantSettingsCommand>, UpdateTenantSettingsValidator>();
    }

    /// <inheritdoc />
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapCreateTenant();
        endpoints.MapGetTenant();
        endpoints.MapListTenants();
        endpoints.MapSuspendTenant();
        endpoints.MapActivateTenant();
        endpoints.MapGetTenantSettings();
        endpoints.MapUpdateTenantSettings();
    }
}
