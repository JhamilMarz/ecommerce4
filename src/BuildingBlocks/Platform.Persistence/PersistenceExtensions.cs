using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.Persistence;

/// <summary>Registration of platform module DbContexts (ADR-0013).</summary>
public static class PersistenceExtensions
{
    /// <summary>Connection string of the <c>platform</c> database, shared by every module.</summary>
    public const string ConnectionStringName = "Platform";

    // Tag of the checks of /health/ready in Platform.Web.
    private const string ReadyTag = "ready";

    /// <summary>
    /// Registers <typeparamref name="TContext"/> on connection string <see cref="ConnectionStringName"/>, with its
    /// migration history table in <paramref name="schema"/>, and a background service that creates the schema and
    /// applies pending migrations at startup. <c>/health/ready</c> answers 503 until every module schema is migrated.
    /// Needs <c>IErrorLog</c> (<c>AddPlatformWeb</c>).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="schema"/> is not snake_case.</exception>
    /// <exception cref="InvalidOperationException">The DbContext or the schema is already registered.</exception>
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string schema)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(schema);
        if (!ModuleSchemaTarget.IsValidSchema(schema))
        {
            throw new ArgumentException("A module schema is snake_case: [a-z][a-z0-9_]{0,62}.", nameof(schema));
        }

        var registered = services
            .Where(descriptor => descriptor.ServiceType == typeof(ModuleSchemaTarget))
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<ModuleSchemaTarget>();
        if (registered.Any(target => target.ContextType == typeof(TContext) || target.Schema == schema))
        {
            throw new InvalidOperationException(
                $"{typeof(TContext).Name} or schema {schema} is already registered: one schema per module DbContext.");
        }

        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddSingleton(new ModuleSchemaTarget(typeof(TContext), schema, !string.IsNullOrWhiteSpace(connectionString)));
        services.AddDbContext<TContext>(options => ModuleSchemaTarget.Configure(options, connectionString, schema));

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ModuleSchemaMigrator<TContext>>();
        services.AddSingleton<IModuleSchemaStatus>(provider => provider.GetRequiredService<ModuleSchemaMigrator<TContext>>());
        services.AddHostedService(provider => provider.GetRequiredService<ModuleSchemaMigrator<TContext>>());

        services.TryAddSingleton<ModuleSchemasHealthCheck>();
        services.AddHealthChecks();
        services.Configure<HealthCheckServiceOptions>(options =>
        {
            // One check for all modules; duplicate names would fail every request.
            if (options.Registrations.Any(registration => registration.Name == ModuleSchemasHealthCheck.Name))
            {
                return;
            }

            options.Registrations.Add(new HealthCheckRegistration(
                ModuleSchemasHealthCheck.Name,
                provider => provider.GetRequiredService<ModuleSchemasHealthCheck>(),
                HealthStatus.Unhealthy,
                [ReadyTag],
                ModuleSchemasHealthCheck.Timeout));
        });

        return services;
    }
}
