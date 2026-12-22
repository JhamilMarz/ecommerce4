using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Testing.Tests;

/// <summary>Real Keycloak with the realm of deploy/keycloak. Slow: the gate skips <c>Category=E2E</c>.</summary>
[Trait("Category", "E2E")]
public sealed class KeycloakFixtureTests(KeycloakFixture keycloak) : IClassFixture<KeycloakFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_IssueAcceptedToken_When_SuperadminLogsIn()
    {
        var token = await keycloak.GetUserTokenAsync(
            KeycloakFixture.SuperadminUsername,
            keycloak.SuperadminPassword,
            Cancellation);

        var claims = Payload(token);
        Assert.Contains("platform-api", Audiences(claims));
        Assert.True(Guid.TryParse(claims.GetProperty("sub").GetString(), out _));
        var roles = claims.GetProperty("realm_access").GetProperty("roles").EnumerateArray().Select(r => r.GetString());
        Assert.Contains("platform-admin", roles);
        Assert.False(claims.TryGetProperty("organization", out _));
        Assert.Equal(keycloak.Authority.ToString(), claims.GetProperty("iss").GetString());
    }

    [Fact]
    public async Task Should_CreateOrganizationButNotReadUsers_When_ProvisionerCallsAdminApi()
    {
        using var client = CreateAdminApiClient(await keycloak.GetProvisionerTokenAsync(Cancellation));

        var created = await CreateOrganizationAsync(client, NewKey());
        var users = await client.GetAsync(new Uri($"admin/realms/{KeycloakFixture.Realm}/users", UriKind.Relative), Cancellation);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
    }

    [Fact]
    public async Task Should_PutOrganizationIdInToken_When_UserIsMember()
    {
        var key = NewKey();
        var credential = Guid.NewGuid().ToString("N");
        using var admin = CreateAdminApiClient(await keycloak.GetAdminTokenAsync(Cancellation));
        using var provisioner = CreateAdminApiClient(await keycloak.GetProvisionerTokenAsync(Cancellation));

        var userId = await CreateUserAsync(admin, $"member-{key}", $"member@{key}.test", credential);
        var organization = await CreateOrganizationAsync(provisioner, key);
        var organizationId = organization.Headers.Location!.Segments[^1];
        // Adding a member reads the user, which the provisioner may not do: the master admin does it.
        var membership = await admin.PostAsJsonAsync(
            new Uri($"admin/realms/{KeycloakFixture.Realm}/organizations/{organizationId}/members", UriKind.Relative),
            userId,
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, membership.StatusCode);

        var token = await keycloak.GetUserTokenAsync($"member-{key}", credential, Cancellation);

        var claim = Payload(token).GetProperty("organization");
        Assert.Equal(JsonValueKind.Object, claim.ValueKind);
        var entry = Assert.Single(claim.EnumerateObject());
        Assert.Equal(key, entry.Name);
        var content = Assert.Single(entry.Value.EnumerateObject());
        Assert.Equal("id", content.Name);
        Assert.Equal(organizationId, content.Value.GetString());
    }

    [Fact]
    public async Task Should_ReturnTokensOrNull_When_RefreshTokenIsAcceptedOrNot()
    {
        var session = await keycloak.LogInAsync(
            KeycloakFixture.SuperadminUsername,
            keycloak.SuperadminPassword,
            Cancellation);

        Assert.NotNull(await keycloak.RefreshAsync(session.RefreshToken, Cancellation));
        Assert.Null(await keycloak.RefreshAsync("not-a-refresh-token", Cancellation));
    }

    private static string NewKey() => $"t{Guid.NewGuid():N}"[..20];

    private static JsonElement Payload(string token)
    {
        var payload = Base64UrlEncoder.Decode(token.Split('.')[1]);
        return JsonDocument.Parse(payload).RootElement.Clone();
    }

    private static IEnumerable<string?> Audiences(JsonElement claims)
    {
        var audience = claims.GetProperty("aud");
        return audience.ValueKind == JsonValueKind.Array
            ? audience.EnumerateArray().Select(a => a.GetString())
            : [audience.GetString()];
    }

    private HttpClient CreateAdminApiClient(string token)
    {
        var client = new HttpClient { BaseAddress = keycloak.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static Task<HttpResponseMessage> CreateOrganizationAsync(HttpClient client, string key) =>
        client.PostAsJsonAsync(
            new Uri($"admin/realms/{KeycloakFixture.Realm}/organizations", UriKind.Relative),
            new
            {
                name = key,
                alias = key,
                domains = new[] { new { name = $"{key}.test" } },
            },
            Cancellation);

    private static async Task<string> CreateUserAsync(HttpClient admin, string username, string email, string password)
    {
        var response = await admin.PostAsJsonAsync(
            new Uri($"admin/realms/{KeycloakFixture.Realm}/users", UriKind.Relative),
            new
            {
                username,
                email,
                emailVerified = true,
                firstName = "Test",
                lastName = "Member",
                enabled = true,
                credentials = new[] { new { type = "password", value = password, temporary = false } },
            },
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return response.Headers.Location!.Segments[^1];
    }
}
