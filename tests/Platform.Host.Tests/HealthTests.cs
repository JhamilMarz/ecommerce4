using System.Net;
using Platform.Testing;

namespace Platform.Host.Tests;

public sealed class HealthTests(HostFactory factory, PostgresFixture postgres)
    : IClassFixture<HostFactory>
{
    [Fact]
    public async Task Should_BeHealthy_When_PlatformAndOpsAnswer()
    {
        var platform = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        var ops = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Platform", platform);
            builder.UseSetting("ConnectionStrings:Ops", ops);
        });
        using var client = host.CreateClient();

        await AssertHealthAsync(client, "/health/ready", HttpStatusCode.OK, "Healthy");
    }

    [Fact]
    public async Task Should_BeLiveButNotReady_When_PlatformConnectionStringIsMissing()
    {
        using var client = factory.CreateClient();

        await AssertHealthAsync(client, "/health/live", HttpStatusCode.OK, "Healthy");
        await AssertHealthAsync(client, "/health/ready", HttpStatusCode.ServiceUnavailable, "Unhealthy");
    }

    private static async Task AssertHealthAsync(HttpClient client, string path, HttpStatusCode status, string body)
    {
        using var response = await client.GetAsync(
            new Uri(path, UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
