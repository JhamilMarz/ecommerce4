using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Platform.Auth;
using Platform.Testing;

namespace Platform.Host.Tests.EndToEnd;

/// <summary>
/// The real host with a migrated database and a real Keycloak. Shared by the tests of one class
/// (<c>IClassFixture</c>): each test uses its own tenant keys.
/// </summary>
public sealed class RealPlatform(PostgresFixture postgres) : IAsyncLifetime
{
    /// <summary>Endpoint of the tests only: the tenant the host reads from the token of the request.</summary>
    public static readonly Uri CurrentTenantUri = new("/test/current-tenant", UriKind.Relative);

    private static readonly string _organizations = $"admin/realms/{KeycloakFixture.Realm}/organizations";

    private HostFactory? _factory;
    private WebApplicationFactory<Program>? _host;

    public KeycloakFixture Keycloak { get; } = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await Keycloak.InitializeAsync();
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        _factory = new HostFactory { Keycloak = Keycloak };
        _host = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Platform", connectionString);
            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, CurrentTenantEndpoint>());
        });

        await WaitUntilReadyAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await Keycloak.DisposeAsync();
    }

    /// <summary>Client of the host that sends this access token.</summary>
    public HttpClient CreateClient(string accessToken)
    {
        var client = _host!.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    /// <summary>Client of the host signed in as <c>superadmin</c>.</summary>
    public async Task<HttpClient> CreateSuperadminClientAsync() => CreateClient(
        await Keycloak.GetUserTokenAsync(
            KeycloakFixture.SuperadminUsername,
            Keycloak.SuperadminPassword,
            Cancellation));

    public async Task<JsonObject> GetOrganizationAsync(Guid id)
    {
        using var admin = await CreateAdminApiClientAsync();
        var organization = await admin.GetFromJsonAsync<JsonObject>(
            new Uri($"{_organizations}/{id}", UriKind.Relative),
            Cancellation);
        return organization!;
    }

    /// <summary>Organization made outside the platform, like the one left by a failed creation.</summary>
    public async Task<Guid> CreateOrganizationAsync(string key)
    {
        using var admin = await CreateAdminApiClientAsync();
        using var response = await admin.PostAsJsonAsync(
            new Uri(_organizations, UriKind.Relative),
            new { name = key, alias = key, domains = new[] { new { name = $"{key}.test" } } },
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Guid.Parse(response.Headers.Location!.Segments[^1]);
    }

    /// <summary>New user that belongs to the organization; returns how to log in.</summary>
    public async Task<(string Username, string Password)> CreateMemberAsync(Guid organizationId)
    {
        var username = $"member-{Guid.NewGuid():N}";
        var credential = Guid.NewGuid().ToString("N");
        // The bootstrap admin: the service account of the platform has no access to users.
        using var admin = await CreateAdminApiClientAsync();
        using var user = await admin.PostAsJsonAsync(
            new Uri($"admin/realms/{KeycloakFixture.Realm}/users", UriKind.Relative),
            new
            {
                username,
                email = $"{username}@members.test",
                emailVerified = true,
                firstName = "Test",
                lastName = "Member",
                enabled = true,
                credentials = new[] { new { type = "password", value = credential, temporary = false } },
            },
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, user.StatusCode);
        using var membership = await admin.PostAsJsonAsync(
            new Uri($"{_organizations}/{organizationId}/members", UriKind.Relative),
            user.Headers.Location!.Segments[^1],
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, membership.StatusCode);
        return (username, credential);
    }

    // A new token for each use: those of the master realm live one minute.
    private async Task<HttpClient> CreateAdminApiClientAsync()
    {
        var token = await Keycloak.GetAdminTokenAsync(Cancellation);
        var client = new HttpClient { BaseAddress = Keycloak.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // The host migrates the module schemas in the background.
    private async Task WaitUntilReadyAsync()
    {
        using var client = _host!.CreateClient();
        var waited = Stopwatch.StartNew();
        while (true)
        {
            using var response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Cancellation);
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The host did not become ready.");
            await Task.Delay(50, Cancellation);
        }
    }

    // Added after the pipeline of the host, so authentication and authorization run first.
    private sealed class CurrentTenantEndpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Run(context => context.Request.Path == CurrentTenantUri.OriginalString
                ? context.Response.WriteAsJsonAsync(
                    context.RequestServices.GetRequiredService<ICurrentUser>().Tenant,
                    context.RequestAborted)
                : Results.NotFound().ExecuteAsync(context));
        };
    }
}
