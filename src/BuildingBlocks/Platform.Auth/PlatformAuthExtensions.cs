using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Platform.Web.Logging;

namespace Platform.Auth;

/// <summary>
/// Entry points every host calls once: <see cref="AddPlatformAuth"/> after <c>AddPlatformWeb</c>, and
/// <see cref="UsePlatformAuth"/> after <c>UsePlatformWeb</c> and before the module endpoints are mapped.
/// </summary>
public static class PlatformAuthExtensions
{
    /// <summary>
    /// Registers local validation of access tokens (options <c>Platform:Auth</c>, checked at startup), a fallback
    /// policy that requires an authenticated user, and Problem Details for 401 and 403.
    /// </summary>
    public static IServiceCollection AddPlatformAuth(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<PlatformAuthOptions>()
            .BindConfiguration(PlatformAuthOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<PlatformAuthOptions>, PlatformAuthOptionsValidator>());

        services.AddHttpContextAccessor();
        services.TryAddScoped<ICurrentUser, CurrentUser>();
        services.AddHybridCache(); // memory only (L1); no distributed cache until the Redis trigger
        services.TryAddScoped<IPermissionChecker, PermissionChecker>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, PermissionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, PlatformAdminHandler>());
        services.TryAddSingleton<IRequestIdentitySource, CurrentUserIdentitySource>();

        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, JwtBearerOptionsSetup>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Endpoints without authorization metadata require a user; opt out with AllowAnonymous.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        services.Replace(
            ServiceDescriptor.Singleton<IAuthorizationMiddlewareResultHandler, ProblemAuthorizationResultHandler>());

        return services;
    }

    /// <summary>Adds authentication and authorization to the request pipeline.</summary>
    public static IApplicationBuilder UsePlatformAuth(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseAuthentication();
        app.Use(static async (context, next) =>
        {
            await SecurityLog.LogRejectedTokenAsync(context).ConfigureAwait(false);
            await next(context).ConfigureAwait(false);
        });
        app.UseRequestIdentityScope();
        app.UseAuthorization();
        return app;
    }
}
