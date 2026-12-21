using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Platform.Web.ErrorLog;

internal static class ErrorLogExtensions
{
    public static IServiceCollection AddPlatformErrorLog(this IServiceCollection services)
    {
        services.AddOptions<ErrorLogOptions>()
            .BindConfiguration(ErrorLogOptions.SectionName)
            .Validate(
                ErrorLogOptions.IsValid,
                "Platform:ErrorLog needs Capacity > 0, 0 < BatchSize <= Capacity and FlushInterval > 0.")
            .ValidateOnStart();

        services.TryAddSingleton<ErrorLogQueue>();
        services.TryAddSingleton<IErrorLog>(static provider => provider.GetRequiredService<ErrorLogQueue>());

        // A host or a test may register another store; the last registration wins.
        services.TryAddSingleton<IErrorLogStore, PostgresErrorLogStore>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ErrorLogSchemaInitializer>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ErrorLogWriter>());

        return services;
    }
}
