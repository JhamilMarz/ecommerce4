using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Testing.Tests;

public sealed class FakeJwtIssuerTests : IAsyncLifetime
{
    private readonly FakeJwtIssuer _issuer = new();
    private WebApplication? _app;
    private HttpClient? _client;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options => options.MapInboundClaims = false);
        builder.Services.AddAuthorization();
        builder.Services.TrustFakeJwtIssuer(_issuer);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapGet("/claims", (HttpContext context) => context.User.Claims
            .GroupBy(claim => claim.Type)
            .ToDictionary(group => group.Key, group => group.Select(claim => claim.Value).ToArray()))
            .RequireAuthorization();

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        _issuer.Dispose();
    }

    [Fact]
    public async Task TenantUserToken_Gives200_AndClaimShapes()
    {
        var userId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var roleIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var token = _issuer.CreateTenantUserToken(
            userId, "acme", tenantId, roleIds, "es", "America/Lima", new Dictionary<string, object> { ["extra"] = "x" });

        var response = await GetAsync(token);
        var claims = await ReadClaimsAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([userId.ToString()], claims["sub"]);
        Assert.Equal(["es"], claims["locale"]);
        Assert.Equal(["America/Lima"], claims["zoneinfo"]);
        Assert.Equal(["x"], claims["extra"]);
        Assert.Equal(roleIds.Select(id => id.ToString()).Order(), claims["roles"].Order());

        using var organization = JsonDocument.Parse(Assert.Single(claims["organization"]));
        Assert.Equal(tenantId.ToString(), organization.RootElement.GetProperty("acme").GetProperty("id").GetString());
    }

    [Fact]
    public async Task PlatformAdminToken_HasRealmRole_AndNoOrganization()
    {
        var response = await GetAsync(_issuer.CreatePlatformAdminToken(Guid.NewGuid()));
        var claims = await ReadClaimsAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(claims.ContainsKey("organization"));
        using var realmAccess = JsonDocument.Parse(Assert.Single(claims["realm_access"]));
        Assert.Equal("platform-admin", realmAccess.RootElement.GetProperty("roles")[0].GetString());
    }

    [Fact]
    public async Task NoToken_Gives401()
    {
        var response = await GetAsync(token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredToken_Gives401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(_issuer.CreateExpiredToken())).StatusCode);

    [Fact]
    public async Task TokenSignedByOtherKey_Gives401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(_issuer.CreateTokenSignedByOtherKey())).StatusCode);

    [Fact]
    public async Task WrongIssuerToken_Gives401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(_issuer.CreateTokenWithWrongIssuer())).StatusCode);

    [Fact]
    public async Task WrongAudienceToken_Gives401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(_issuer.CreateTokenWithWrongAudience())).StatusCode);

    [Fact]
    public async Task TokenOfAnotherIssuerInstance_Gives401()
    {
        using var other = new FakeJwtIssuer();

        var response = await GetAsync(other.CreatePlatformAdminToken(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<HttpResponseMessage> GetAsync(string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/claims");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await _client!.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<Dictionary<string, string[]>> ReadClaimsAsync(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.OK)
        {
            return [];
        }

        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(json)!;
    }
}
