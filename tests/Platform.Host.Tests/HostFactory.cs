using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Platform.Testing;

namespace Platform.Host.Tests;

/// <summary>
/// Host for tests. It clears the connection strings, so a developer's user secret never
/// points a test at the development stack; a test that needs a database sets one from Platform.Testing.
/// Tokens come from <see cref="Issuer"/>, never from Keycloak.
/// </summary>
public sealed class HostFactory : WebApplicationFactory<Program>
{
    public const string Authority = "https://fake-issuer.test/realms/platform";

    /// <summary>Signs the tokens the host trusts.</summary>
    public FakeJwtIssuer Issuer { get; } = new();

    /// <summary>Client that sends a valid tenant user token.</summary>
    public HttpClient CreateAuthenticatedClient()
    {
        var client = CreateClient();
        var token = Issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", Guid.NewGuid());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("ConnectionStrings:Ops", string.Empty);
        builder.UseSetting("ConnectionStrings:Platform", string.Empty);
        builder.UseSetting("Platform:Auth:Authority", Authority);
        builder.UseSetting("Platform:Auth:Audience", FakeJwtIssuer.Audience);
        // Fake values: required at startup, and no host test calls the Admin API.
        builder.UseSetting("Platform:Keycloak:BaseUrl", "https://fake-keycloak.test");
        builder.UseSetting("Platform:Keycloak:Realm", "platform");
        builder.UseSetting("Platform:Keycloak:ClientId", "fake-client");
        builder.UseSetting("Platform:Keycloak:ClientSecret", "fake-value");
        builder.ConfigureTestServices(services => services.TrustFakeJwtIssuer(Issuer));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Issuer.Dispose();
        }

        base.Dispose(disposing);
    }
}
