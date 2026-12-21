using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Platform.Web.ErrorLog;

namespace Platform.Web.Health;

internal static class HealthExtensions
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    private const string ReadyTag = "ready";

    public static IServiceCollection AddPlatformHealth(this IServiceCollection services) =>
        // The error log is not needed to serve requests, so losing it only degrades the service.
        services.AddDatabaseCheck("error-log", PostgresErrorLogStore.ConnectionStringName, HealthStatus.Degraded);

    public static IServiceCollection AddDatabaseCheck(
        this IServiceCollection services,
        string checkName,
        string connectionStringName,
        HealthStatus failureStatus)
    {
        services.AddHealthChecks();
        services.TryAddKeyedSingleton(
            checkName,
            (provider, _) => new DatabaseHealthCheck(
                provider.GetRequiredService<IConfiguration>(),
                connectionStringName));

        services.Configure<HealthCheckServiceOptions>(options =>
        {
            // Registering twice is harmless; duplicate names would fail every request.
            if (options.Registrations.Any(registration => registration.Name == checkName))
            {
                return;
            }

            options.Registrations.Add(new HealthCheckRegistration(
                checkName,
                provider => provider.GetRequiredKeyedService<DatabaseHealthCheck>(checkName),
                failureStatus,
                [ReadyTag],
                DatabaseHealthCheck.Timeout));
        });

        return services;
    }

    public static void MapPlatformHealth(this IEndpointRouteBuilder endpoints)
    {
        // The default writer sends the overall status only, with no-cache headers.
        endpoints.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = static _ => false })
            .AllowAnonymous();
        endpoints.MapHealthChecks(
                ReadyPath,
                new HealthCheckOptions { Predicate = static check => check.Tags.Contains(ReadyTag) })
            .AllowAnonymous();
    }
}
