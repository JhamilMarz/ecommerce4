using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Platform.Modules.Identity.Users;

namespace Platform.Modules.Identity.Tests;

public sealed class PlatformIdentityOptionsTests
{
    private const string ClientId = "InvitationClientId";
    private const string RedirectUri = "InvitationRedirectUri";
    private const string Lifetime = "InvitationLifetime";

    [Fact]
    public void Startup_RequiredValues_UsesTheDefaultLifetime()
    {
        using var provider = CreateProvider(Environments.Production, null, null);

        provider.GetRequiredService<IStartupValidator>().Validate();

        var options = provider.GetRequiredService<IOptions<PlatformIdentityOptions>>().Value;
        Assert.Equal("platform-spa", options.InvitationClientId);
        Assert.Equal("https://app.test/welcome", options.InvitationRedirectUri);
        Assert.Equal(TimeSpan.FromHours(24), options.InvitationLifetime);
    }

    [Theory]
    [InlineData("Development", RedirectUri, "http://localhost:5173/")]
    [InlineData("Production", Lifetime, "00:01:00")]
    [InlineData("Production", Lifetime, "30.00:00:00")]
    public void Startup_AcceptedValue_Starts(string environment, string key, string value)
    {
        using var provider = CreateProvider(environment, key, value);

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    [Theory]
    [InlineData(ClientId, "")]
    [InlineData(RedirectUri, " ")]
    [InlineData(RedirectUri, "/welcome")]
    [InlineData(RedirectUri, "ftp://app.test/")]
    [InlineData(RedirectUri, "https://user@app.test/")]
    [InlineData(RedirectUri, "https://app.test/#welcome")]
    [InlineData(RedirectUri, "http://app.test/")]
    [InlineData(Lifetime, "00:00:59")]
    [InlineData(Lifetime, "30.00:00:01")]
    public void Startup_InvalidValue_FailsNamingTheKey(string key, string value)
    {
        using var provider = CreateProvider(Environments.Production, key, value);

        var exception = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.StartsWith($"Platform:Identity:{key} ", Assert.Single(exception.Failures), StringComparison.Ordinal);
    }

    private static ServiceProvider CreateProvider(string environment, string? key, string? value)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Platform:Keycloak:BaseUrl"] = "https://keycloak:8443",
            ["Platform:Keycloak:Realm"] = "platform",
            ["Platform:Keycloak:ClientId"] = "platform-provisioner",
            ["Platform:Keycloak:ClientSecret"] = "stub",
            [$"Platform:Identity:{ClientId}"] = "platform-spa",
            [$"Platform:Identity:{RedirectUri}"] = "https://app.test/welcome",
        };
        if (key is not null)
        {
            settings[$"Platform:Identity:{key}"] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        new IdentityModule().AddServices(services, configuration);
        return services.BuildServiceProvider();
    }
}
