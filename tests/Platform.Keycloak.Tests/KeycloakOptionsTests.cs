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
}
