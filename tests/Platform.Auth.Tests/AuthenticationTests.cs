using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Platform.SharedKernel.Results;
using Platform.Testing;

namespace Platform.Auth.Tests;

public sealed class AuthenticationTests : IDisposable
{
    private readonly FakeJwtIssuer _issuer = new();

    public static TheoryData<string> InvalidTokens => ["missing", "garbage", "expired", "other-key", "wrong-issuer", "wrong-audience"];

    [Fact]
    public async Task Should_ReachEndpoint_When_TokenIsValid()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var token = _issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", Guid.NewGuid());

        using var response = await SendAsync(app, AuthTestApp.ClaimsPath, token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Should_KeepJwtClaimNames_When_TokenIsValid()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var userId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        Guid[] roles = [Guid.NewGuid(), Guid.NewGuid()];
        var token = _issuer.CreateTenantUserToken(userId, "acme", tenantId, roles, locale: "es-BO", zone: "America/La_Paz");

        using var response = await SendAsync(app, AuthTestApp.ClaimsPath, token);
        var claims = await response.Content.ReadFromJsonAsync<AuthTestApp.ClaimDto[]>(TestContext.Current.CancellationToken);

        Assert.NotNull(claims);
        Assert.Contains(new AuthTestApp.ClaimDto("sub", userId.ToString()), claims);
        Assert.Contains(new AuthTestApp.ClaimDto("locale", "es-BO"), claims);
        Assert.Contains(new AuthTestApp.ClaimDto("zoneinfo", "America/La_Paz"), claims);
        Assert.Equal(
            roles.Select(r => r.ToString()).Order(),
            claims.Where(c => c.Type == "roles").Select(c => c.Value).Order());
        var organization = Assert.Single(claims, c => c.Type == "organization");
        Assert.Contains(tenantId.ToString(), organization.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(claims, c => c.Type.StartsWith("http://", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task Should_ReturnUnauthorizedProblem_When_TokenIsMissingOrInvalid(string kind)
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);

        using var response = await SendAsync(app, AuthTestApp.ClaimsPath, TokenOf(kind));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        if (kind != "missing")
        {
            Assert.Contains("error=\"invalid_token\"", challenge.Parameter, StringComparison.Ordinal);
        }

        await AssertProblemAsync(response, GeneralErrorCodes.Unauthorized, 401);
    }

    [Fact]
    public async Task Should_ReturnForbiddenProblem_When_AuthorizationIsDenied()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var token = _issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", Guid.NewGuid());

        using var response = await SendAsync(app, AuthTestApp.ForbiddenPath, token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertProblemAsync(response, GeneralErrorCodes.Forbidden, 403);
    }

    [Fact]
    public async Task Should_ReturnUnauthorizedProblem_When_PolicyEndpointHasNoToken()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);

        using var response = await SendAsync(app, AuthTestApp.ForbiddenPath, token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertProblemAsync(response, GeneralErrorCodes.Unauthorized, 401);
    }

    [Fact]
    public async Task Should_Answer_When_EndpointAllowsAnonymous()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);

        using var response = await SendAsync(app, AuthTestApp.AnonymousPath, token: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Should_AnswerHealth_When_TokenIsMissing(string path)
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);

        using var response = await SendAsync(app, path, token: null);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    public void Dispose() => _issuer.Dispose();

    internal static async Task<HttpResponseMessage> SendAsync(
        Microsoft.AspNetCore.Builder.WebApplication app,
        string path,
        string? token)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, string code, int status)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var root = body.RootElement;
        Assert.Equal(code, root.GetProperty("code").GetString());
        Assert.Equal(status, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("traceId").GetString()));
    }

    private string? TokenOf(string kind) => kind switch
    {
        "missing" => null,
        "garbage" => "not-a-jwt",
        "expired" => _issuer.CreateExpiredToken(),
        "other-key" => _issuer.CreateTokenSignedByOtherKey(),
        "wrong-issuer" => _issuer.CreateTokenWithWrongIssuer(),
        "wrong-audience" => _issuer.CreateTokenWithWrongAudience(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
