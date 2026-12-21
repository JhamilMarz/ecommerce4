using System.Net;
using System.Text.Json;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests;

public sealed class AuthTests(HostFactory factory)
    : IClassFixture<HostFactory>
{
    [Fact]
    public async Task Should_ReturnUnauthorizedProblem_When_TokenIsMissing()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            new Uri("/api/anything", UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(GeneralErrorCodes.Unauthorized, body.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task Should_ReturnUnauthorized_When_TokenIsExpired()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Issuer.CreateExpiredToken());

        using var response = await client.GetAsync(
            new Uri("/api/anything", UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Should_PassAuthentication_When_TokenIsValid()
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            new Uri("/api/anything", UriKind.Relative),
            TestContext.Current.CancellationToken);

        // Authenticated: the request reaches routing, which has no such endpoint.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Should_AnswerHealth_When_TokenIsMissing(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("Platform:Auth:Authority")]
    [InlineData("Platform:Auth:Audience")]
    public async Task Should_FailStartupNamingTheKey_When_AuthOptionIsMissing(string key)
    {
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting(key, string.Empty));

        var exception = Assert.ThrowsAny<Exception>(() => host.CreateClient());

        Assert.Contains(key, exception.ToString(), StringComparison.Ordinal);
    }
}
