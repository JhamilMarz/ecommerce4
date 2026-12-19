using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Web.Modules;

/// <summary>
/// Entry point of a module. The host lists its modules explicitly and passes them to
/// <see cref="ModuleExtensions.AddModules"/>.
/// </summary>
public interface IModule
{
    /// <summary>Unique module name. Names are compared ignoring case.</summary>
    string Name { get; }

    /// <summary>Registers the services of the module.</summary>
    void AddServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>Maps the endpoints of the module.</summary>
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
