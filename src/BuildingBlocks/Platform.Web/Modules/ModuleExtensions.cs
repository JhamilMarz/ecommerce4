using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Web.Modules;

/// <summary>
/// Composes a host from a list of modules: <see cref="AddModules"/> for services and
/// <see cref="MapModules"/> for endpoints.
/// </summary>
public static class ModuleExtensions
{
    /// <summary>Registers the services of every module, in list order. Call it once per host.</summary>
    /// <exception cref="InvalidOperationException">
    /// Two modules have the same name, or modules were already added.
    /// </exception>
    public static IServiceCollection AddModules(
        this IServiceCollection services,
        IConfiguration configuration,
        params IReadOnlyList<IModule> modules)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(modules);

        if (services.Any(descriptor => descriptor.ServiceType == typeof(ModuleList)))
        {
            throw new InvalidOperationException("Modules were already added. Pass all of them in one AddModules call.");
        }

        // Checked before any registration, so a rejected list leaves the services untouched.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules)
        {
            if (!names.Add(module.Name))
            {
                throw new InvalidOperationException($"Module '{module.Name}' is listed more than once. Module names must be unique.");
            }
        }

        services.AddSingleton(new ModuleList([.. modules]));
        foreach (var module in modules)
        {
            module.AddServices(services, configuration);
        }

        return services;
    }

    /// <summary>Maps the endpoints of every module registered with <see cref="AddModules"/>.</summary>
    public static IEndpointRouteBuilder MapModules(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        foreach (var module in endpoints.ServiceProvider.GetRequiredService<ModuleList>().Modules)
        {
            module.MapEndpoints(endpoints);
        }

        return endpoints;
    }

    private sealed record ModuleList(IReadOnlyList<IModule> Modules);
}
