using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Platform.Keycloak.Tests;

public sealed class KeycloakOptionsTests
{
    [Theory]
    [InlineData("BaseUrl", null)]
    [InlineData("BaseUrl", "keycloak-value")]
    [InlineData("BaseUrl", "ftp://keycloak-value")]
    [InlineData("BaseUrl", "http://user-value@keycloak")]
    [InlineData("BaseUrl", "http://keycloak?value")]
    [InlineData("Realm", null)]
    [InlineData("Realm", "realm/value")]
    [InlineData("ClientId", " ")]
    [InlineData("ClientSecret", null)]
    public async Task Start_InvalidOption_FailsNamingTheKeyOnly(string key, string? value)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Platform:Keycloak:BaseUrl"] = "http://keycloak:8080",
            ["Platform:Keycloak:Realm"] = "platform",
            ["Platform:Keycloak:ClientId"] = "platform-api",
            ["Platform:Keycloak:ClientSecret"] = "stub",
            [$"Platform:Keycloak:{key}"] = value,
        };
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddKeycloakAdminClient<AdminClient>();
        using var host = builder.Build();

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains($"Platform:Keycloak:{key}", exception.Message, StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(value))
        {
            Assert.DoesNotContain(value, exception.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Start_HttpBaseUrlOutsideDevelopment_FailsNamingTheKey(string environment)
    {
        using var host = CreateHost(environment, "http://keycloak:8080");

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Equal(
            "Platform:Keycloak:BaseUrl must use https outside Development.",
            Assert.Single(exception.Failures));
    }

    [Theory]
    [InlineData("Development", "http://keycloak:8080")]
    [InlineData("Production", "https://keycloak:8443")]
    public async Task Start_AcceptedBaseUrl_Starts(string environment, string baseUrl)
    {
        using var host = CreateHost(environment, baseUrl);

        await host.StartAsync(TestContext.Current.CancellationToken);
    }

    private static IHost CreateHost(string environment, string baseUrl)
    {
        var builder = Host.CreateEmptyApplicationBuilder(
            new HostApplicationBuilderSettings { EnvironmentName = environment });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Platform:Keycloak:BaseUrl"] = baseUrl,
            ["Platform:Keycloak:Realm"] = "platform",
            ["Platform:Keycloak:ClientId"] = "platform-api",
            ["Platform:Keycloak:ClientSecret"] = "stub",
        });
        builder.Services.AddKeycloakAdminClient<AdminClient>();
        return builder.Build();
    }
}
