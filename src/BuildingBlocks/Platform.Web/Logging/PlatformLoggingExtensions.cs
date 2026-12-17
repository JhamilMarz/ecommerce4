using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Web.Logging;

internal static class PlatformLoggingExtensions
{
    // These write Information lines for every request or call.
    private static readonly string[] _noisyCategories =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "System.Net.Http.HttpClient",
    ];

    public static IServiceCollection AddPlatformLogging(this IServiceCollection services)
    {
        services.AddLogging(logging => logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
        }));

        services.Configure<LoggerFactoryOptions>(options =>
            options.ActivityTrackingOptions |= ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId);

        services.Configure<LoggerFilterOptions>(options =>
        {
            // Inserted first, so that configuration for the same category still wins.
            foreach (var category in _noisyCategories)
            {
                options.Rules.Insert(0, new LoggerFilterRule(null, category, LogLevel.Warning, null));
            }
        });

        services.Replace(ServiceDescriptor.Singleton<ILoggerFactory>(static provider => new PathFreeLoggerFactory(
            new LoggerFactory(
                provider.GetServices<ILoggerProvider>(),
                provider.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>(),
                provider.GetRequiredService<IOptions<LoggerFactoryOptions>>(),
                provider.GetService<IExternalScopeProvider>()))));

        services.AddOptions<RequestLoggingOptions>().BindConfiguration(RequestLoggingOptions.SectionName);
        services.TryAddSingleton(static provider =>
        {
            var configured = provider.GetRequiredService<IConfiguration>()[PlatformService.NameKey];
            return new PlatformService(string.IsNullOrWhiteSpace(configured)
                ? provider.GetRequiredService<IHostEnvironment>().ApplicationName
                : configured);
        });

        return services;
    }
}
