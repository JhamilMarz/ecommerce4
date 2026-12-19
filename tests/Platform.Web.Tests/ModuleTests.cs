using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Web.Modules;

namespace Platform.Web.Tests;

public sealed class ModuleTests
{
    [Fact]
    public async Task Should_RegisterServicesAndServeEndpoints_When_TwoModulesAreAdded()
    {
        await using var app = await TestApp.StartAsync(
            endpoints => endpoints.MapModules(),
            configure: builder =>
            {
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["alpha:greeting"] = "hello",
                    ["beta:greeting"] = "bye",
                });
                builder.Services.AddModules(builder.Configuration, new FixtureModule("alpha"), new FixtureModule("beta"));
            });
        using var client = app.GetTestClient();

        var alpha = await client.GetStringAsync(new Uri("/alpha", UriKind.Relative), TestContext.Current.CancellationToken);
        var beta = await client.GetStringAsync(new Uri("/beta", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal("hello", alpha);
        Assert.Equal("bye", beta);
    }

    [Theory]
    [InlineData("alpha")]
    [InlineData("ALPHA")]
    public void AddModules_DuplicateName_ThrowsNamingTheModule(string duplicate)
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => services.AddModules(configuration, new FixtureModule("alpha"), new FixtureModule(duplicate)));

        Assert.Contains($"'{duplicate}'", exception.Message, StringComparison.Ordinal);
        Assert.Empty(services);
    }

    [Fact]
    public void AddModules_CalledTwice_Throws()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        services.AddModules(configuration, new FixtureModule("alpha"));

        Assert.Throws<InvalidOperationException>(
            () => services.AddModules(configuration, new FixtureModule("beta")));
    }

    private sealed class FixtureModule(string name) : IModule
    {
        public string Name => name;

        public void AddServices(IServiceCollection services, IConfiguration configuration) =>
            services.AddKeyedSingleton(name, new Greeting(configuration[$"{name}:greeting"] ?? string.Empty));

        public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet($"/{name}", (IServiceProvider provider) => provider.GetRequiredKeyedService<Greeting>(name).Text);
    }

    private sealed record Greeting(string Text);
}
