using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Platform.Keycloak;

/// <summary>Registration of clients of the Keycloak Admin API.</summary>
public static class PlatformKeycloakExtensions
{
    /// <summary>
    /// Registers <typeparamref name="TClient"/> as a typed client of the Admin API of the configured realm
    /// (options <c>Platform:Keycloak</c>, checked at startup), authorized with the service account.
    /// Use relative URIs without a leading slash. Do not add retry handlers.
    /// </summary>
    public static IHttpClientBuilder AddKeycloakAdminClient<TClient>(this IServiceCollection services)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<PlatformKeycloakOptions>()
            .BindConfiguration(PlatformKeycloakOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<PlatformKeycloakOptions>, PlatformKeycloakOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<KeycloakTokenCache>();

        services.AddHttpClient(KeycloakTokenCache.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(CreatePrimaryHandler)
            .RedactLoggedHeaders(static _ => true);

        return services.AddHttpClient<TClient>()
            .ConfigureHttpClient(static (provider, client) =>
            {
                client.BaseAddress = KeycloakUrls.AdminBase(
                    provider.GetRequiredService<IOptions<PlatformKeycloakOptions>>().Value);
                client.Timeout = Timeout.InfiniteTimeSpan; // per attempt, in KeycloakTokenHandler
            })
            .ConfigurePrimaryHttpMessageHandler(CreatePrimaryHandler)
            .AddHttpMessageHandler(static provider => new KeycloakTokenHandler(
                provider.GetRequiredService<KeycloakTokenCache>(),
                provider.GetRequiredService<TimeProvider>()))
            .RedactLoggedHeaders(static _ => true);
    }

    // No redirects: a 307 of the token endpoint would send the credentials to another address.
    private static SocketsHttpHandler CreatePrimaryHandler() => new() { AllowAutoRedirect = false, UseCookies = false };
}
