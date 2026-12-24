using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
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
/// The real host with a migrated database and a real Keycloak. Shared by the end-to-end classes
/// (<see cref="RealPlatformGroup"/>): each test uses its own tenant keys and emails.
/// Until E06 there is no permission source and no <c>roles</c> claim, so the host of the tests gives every
/// caller a role with <c>identity.users.read</c> and <c>identity.users.update</c>; the tokens themselves are real.
/// </summary>
public sealed class RealPlatform(PostgresFixture postgres) : IAsyncLifetime
{
    /// <summary>Endpoint of the tests only: the tenant the host reads from the token of the request.</summary>
    public static readonly Uri CurrentTenantUri = new("/test/current-tenant", UriKind.Relative);

    /// <summary>Endpoint of the tests only: <see cref="CurrentUserData"/> of the request.</summary>
    public static readonly Uri CurrentUserUri = new("/test/current-user", UriKind.Relative);

    private static readonly Guid _userUpdaterRole = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly string _organizations = $"admin/realms/{KeycloakFixture.Realm}/organizations";
    private static readonly string _users = $"admin/realms/{KeycloakFixture.Realm}/users";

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
            builder.ConfigureTestServices(services => services
                .AddSingleton<IStartupFilter, CurrentUserEndpoints>()
                .AddSingleton<IClaimsTransformation, UpdaterRoleClaim>()
                .AddSingleton<IPermissionSource, UpdaterPermissions>());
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
        // The bootstrap admin, although the service account of the platform may manage users (ADR-0015): the setup
        // of a test must not depend on the access under test.
        using var admin = await CreateAdminApiClientAsync();
        using var user = await admin.PostAsJsonAsync(
            new Uri(_users, UriKind.Relative),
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

    /// <summary>Takes the user out of the organization; the user itself stays.</summary>
    public async Task RemoveMemberAsync(Guid organizationId, Guid userId)
    {
        using var admin = await CreateAdminApiClientAsync();
        using var response = await admin.DeleteAsync(
            new Uri($"{_organizations}/{organizationId}/members/{userId}", UriKind.Relative),
            Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    /// <summary>The user as the Admin API of Keycloak shows it.</summary>
    public async Task<JsonObject> GetUserAsync(Guid userId)
    {
        using var admin = await CreateAdminApiClientAsync();
        var user = await admin.GetFromJsonAsync<JsonObject>(
            new Uri($"{_users}/{userId}", UriKind.Relative),
            Cancellation);
        return user!;
    }

    /// <summary>Gives the user the attribute <c>roles</c>, which only an administrator may edit.</summary>
    public async Task SetRolesAttributeAsync(Guid userId, params string[] roles)
    {
        var user = await GetUserAsync(userId);
        user["attributes"]!["roles"] = new JsonArray([.. roles.Select(role => JsonValue.Create(role))]);
        await PutAsync($"{_users}/{userId}", user);
    }

    /// <summary>
    /// Does with the bootstrap admin what the invited person does on the forms of the email link: sets a
    /// credential, verifies the address and ends the required actions. Returns the credential.
    /// </summary>
    public async Task<string> AcceptInvitationAsync(Guid userId)
    {
        var credential = Guid.NewGuid().ToString("N");
        await PutAsync(
            $"{_users}/{userId}/reset-password",
            new JsonObject { ["type"] = "password", ["value"] = credential, ["temporary"] = false });
        var user = await GetUserAsync(userId);
        user["emailVerified"] = true;
        user["requiredActions"] = new JsonArray();
        await PutAsync($"{_users}/{userId}", user);
        return credential;
    }

    private async Task PutAsync(string path, JsonObject body)
    {
        using var admin = await CreateAdminApiClientAsync();
        using var response = await admin.PutAsJsonAsync(new Uri(path, UriKind.Relative), body, Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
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
    private sealed class CurrentUserEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Run(context =>
            {
                var user = context.RequestServices.GetRequiredService<ICurrentUser>();
                if (context.Request.Path == CurrentTenantUri.OriginalString)
                {
                    return context.Response.WriteAsJsonAsync(user.Tenant, context.RequestAborted);
                }

                return context.Request.Path == CurrentUserUri.OriginalString
                    ? context.Response.WriteAsJsonAsync(
                        new CurrentUserData(user.UserId, user.Tenant, user.Locale, user.TimeZone),
                        context.RequestAborted)
                    : Results.NotFound().ExecuteAsync(context);
            });
        };
    }

    private sealed class UpdaterRoleClaim : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            var transformed = principal.Clone();
            transformed.AddIdentity(new ClaimsIdentity([new Claim("roles", _userUpdaterRole.ToString())]));
            return Task.FromResult(transformed);
        }
    }

    private sealed class UpdaterPermissions : IPermissionSource
    {
        public Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> GetRolePermissionsAsync(
            Guid tenantId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlySet<string>>>(
                new Dictionary<Guid, IReadOnlySet<string>>
                {
                    [_userUpdaterRole] = new HashSet<string> { "identity.users.read", "identity.users.update" },
                });
    }
}

/// <summary>What <c>ICurrentUser</c> holds for a request.</summary>
public sealed record CurrentUserData(Guid UserId, CurrentTenant? Tenant, string? Locale, string? TimeZone);
