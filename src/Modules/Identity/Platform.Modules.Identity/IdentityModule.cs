using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Platform.Keycloak;
using Platform.Modules.Identity.Features.DisableUser;
using Platform.Modules.Identity.Features.EnableUser;
using Platform.Modules.Identity.Features.GetUser;
using Platform.Modules.Identity.Features.InviteTenantUser;
using Platform.Modules.Identity.Features.InviteUser;
using Platform.Modules.Identity.Features.ListUsers;
using Platform.Modules.Identity.Features.ResendInvitation;
using Platform.Modules.Identity.Features.UpdateUser;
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
        services.AddOptions<PlatformIdentityOptions>()
            .BindConfiguration(PlatformIdentityOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PlatformIdentityOptions>, PlatformIdentityOptionsValidator>();

        services.AddKeycloakAdminClient<KeycloakTenantUsers>();
        services.AddTransient<ITenantUsers>(
            static provider => provider.GetRequiredService<KeycloakTenantUsers>());

        // One line per validator; without it the pipeline skips the validation. Mediator registers the handlers.
        services.AddScoped<IValidator<InviteUserCommand>, InviteUserValidator>();
        services.AddScoped<IValidator<InviteTenantUserCommand>, InviteTenantUserValidator>();
        services.AddScoped<IValidator<ListUsersQuery>, ListUsersValidator>();
        services.AddScoped<IValidator<UpdateUserCommand>, UpdateUserValidator>();
    }

    /// <inheritdoc />
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapInviteUser();
        endpoints.MapInviteTenantUser();
        endpoints.MapResendInvitation();
        endpoints.MapGetUser();
        endpoints.MapListUsers();
        endpoints.MapDisableUser();
        endpoints.MapEnableUser();
        endpoints.MapUpdateUser();
    }
}
