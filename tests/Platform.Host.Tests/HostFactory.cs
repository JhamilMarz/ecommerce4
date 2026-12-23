using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Platform.Testing;

namespace Platform.Host.Tests;

/// <summary>
/// Host for tests. It clears the connection strings, so a developer's user secret never
/// points a test at the development stack; a test that needs a database sets one from Platform.Testing.
/// Tokens come from <see cref="Issuer"/>, unless an end-to-end test sets <see cref="Keycloak"/>.
/// </summary>
public sealed class HostFactory : WebApplicationFactory<Program>
{
    public const string Authority = "https://fake-issuer.test/realms/platform";

    /// <summary>Signs the tokens the host trusts.</summary>
    public FakeJwtIssuer Issuer { get; } = new();

    /// <summary>Started real Keycloak. When set, the host trusts its realm and not <see cref="Issuer"/>.</summary>
    public KeycloakFixture? Keycloak { get; init; }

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
        builder.UseSetting("Platform:Auth:Audience", FakeJwtIssuer.Audience);
        if (Keycloak is null)
        {
            // Fake values: required at startup, and no test with the fake issuer calls the real Admin API.
            builder.UseSetting("Platform:Auth:Authority", Authority);
            builder.UseSetting("Platform:Keycloak:BaseUrl", "https://fake-keycloak.test");
            builder.UseSetting("Platform:Keycloak:Realm", "platform");
            builder.UseSetting("Platform:Keycloak:ClientId", "fake-client");
            builder.UseSetting("Platform:Keycloak:ClientSecret", "fake-value");
            builder.UseSetting("Platform:Identity:InvitationClientId", "fake-spa");
            builder.UseSetting("Platform:Identity:InvitationRedirectUri", "https://fake-spa.test/");
            builder.ConfigureTestServices(services => services.TrustFakeJwtIssuer(Issuer));
        }
        else
        {
            // The container speaks http, which the platform accepts only in Development.
            builder.UseEnvironment("Development");
            builder.UseSetting("Platform:Auth:Authority", Keycloak.Authority.ToString());
            builder.UseSetting("Platform:Keycloak:BaseUrl", Keycloak.BaseAddress.ToString());
            builder.UseSetting("Platform:Keycloak:Realm", KeycloakFixture.Realm);
            builder.UseSetting("Platform:Keycloak:ClientId", KeycloakFixture.ProvisionerClientId);
            builder.UseSetting("Platform:Keycloak:ClientSecret", Keycloak.ProvisionerSecret);
        }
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
