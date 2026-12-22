using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Platform.MultiTenancy;

/// <summary>Registration of the tenant context and of tenant DbContexts (ADR-0003).</summary>
public static class MultiTenancyExtensions
{
    /// <summary>
    /// Registers the scoped <see cref="ITenantContext"/> and the singleton <see cref="ITenantSchemaMigrator"/> (plus
    /// <see cref="TimeProvider.System"/> when no <see cref="TimeProvider"/> is registered). Call after
    /// <c>AddPlatformAuth</c> so requests get the tenant of the token; without it, only explicitly set tenants exist.
    /// </summary>
    public static IServiceCollection AddPlatformMultiTenancy(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<ITenantContext, TenantContext>();
        services.TryAddScoped<TenantSearchPathInterceptor>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ITenantSchemaMigrator, TenantSchemaMigrator>();
        return services;
    }

    /// <summary>
    /// Registers a scoped DbContext whose tables live in the tenant schema: one connection string (one pool) and one
    /// model for every tenant; each opened connection gets <c>search_path</c> = the tenant schema. Opening a
    /// connection without a tenant throws <see cref="InvalidOperationException"/>. Never use DbContext pooling.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="connectionString">The product database; the same for every tenant.</param>
    /// <param name="configureNpgsql">Optional provider options.</param>
    /// <exception cref="ArgumentException">
    /// The connection string sets <c>No Reset On Close</c> or <c>Multiplexing</c>: both would leak the search path
    /// of one tenant to another.
    /// </exception>
    public static IServiceCollection AddTenantDbContext<TContext>(
        this IServiceCollection services,
        string connectionString,
        Action<NpgsqlDbContextOptionsBuilder>? configureNpgsql = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.NoResetOnClose || settings.Multiplexing)
        {
            throw new ArgumentException(
                "A tenant connection string must not set 'No Reset On Close' or 'Multiplexing'.",
                nameof(connectionString));
        }

        services.AddPlatformMultiTenancy();
        services.AddDbContext<TContext>((provider, options) => options
            .UseNpgsql(connectionString, configureNpgsql)
            .AddInterceptors(provider.GetRequiredService<TenantSearchPathInterceptor>()));
        return services;
    }

    /// <summary>
    /// Opts a tenant DbContext into lazy schema provisioning: registers the in-memory set of ready schemas. Add the
    /// middleware with <see cref="UseTenantSchema{TContext}"/>. Hosts without tenant schemas do not call it.
    /// </summary>
    public static IServiceCollection AddTenantSchema<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddPlatformMultiTenancy();
        services.TryAddSingleton<TenantSchemaProvisioner<TContext>>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, TenantMigrationRunner<TContext>>());
        return services;
    }

    /// <summary>
    /// Migrates the schema of the tenant of the request on its first request, before the endpoint runs. Call after
    /// authentication. Needs <see cref="AddTenantSchema{TContext}"/> and an <c>IErrorLog</c> (<c>AddPlatformWeb</c>).
    /// </summary>
    public static IApplicationBuilder UseTenantSchema<TContext>(this IApplicationBuilder app)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.UseMiddleware<TenantSchemaMiddleware<TContext>>();
    }

    /// <summary>
    /// Creates a DI scope for background work of one tenant, without <c>HttpContext</c>. Dispose the scope.
    /// </summary>
    public static AsyncServiceScope CreateTenantScope(this IServiceScopeFactory scopeFactory, TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(tenant);

        var scope = scopeFactory.CreateAsyncScope();
        try
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }
}
