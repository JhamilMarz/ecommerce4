using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using static Platform.Testing.Tests.KeycloakAdminApi;

namespace Platform.Testing.Tests;

/// <summary>Real Keycloak with the realm of deploy/keycloak. Slow: the gate skips <c>Category=E2E</c>.</summary>
[Trait("Category", "E2E")]
[Collection(KeycloakGroup.Name)]
public sealed class KeycloakFixtureTests(KeycloakFixture keycloak)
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
    public async Task Should_PutOrganizationIdInToken_When_UserIsMember()
    {
        var key = NewKey();
        var credential = Guid.NewGuid().ToString("N");
        using var provisioner = keycloak.CreateAdminApiClient(await keycloak.GetProvisionerTokenAsync(Cancellation));

        var userId = await provisioner.CreateUserAsync(key, credential);
        using var organization = await provisioner.CreateOrganizationAsync(key);
        var organizationId = organization.Headers.Location!.Segments[^1];
        using var membership = await provisioner.PostAsJsonAsync(
            Path($"organizations/{organizationId}/members"),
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
}
