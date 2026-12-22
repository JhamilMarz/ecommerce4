using System.Diagnostics;
using System.Net;
using Npgsql;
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

        await WaitUntilReadyAsync(client);

        await AssertHealthAsync(client, "/health/ready", HttpStatusCode.OK, "Healthy");
    }

    [Fact]
    public async Task Should_CreateTenantsTable_When_HostStarts()
    {
        var platform = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var host = factory.WithWebHostBuilder(
            builder => builder.UseSetting("ConnectionStrings:Platform", platform));
        using var client = host.CreateClient();

        await WaitUntilReadyAsync(client);

        await using var dataSource = NpgsqlDataSource.Create(platform);
        await using var command = dataSource.CreateCommand("SELECT to_regclass('tenants.tenants') IS NOT NULL");
        Assert.True(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) is true);
    }

    [Fact]
    public async Task Should_BeLiveButNotReady_When_PlatformConnectionStringIsMissing()
    {
        using var client = factory.CreateClient();

        await AssertHealthAsync(client, "/health/live", HttpStatusCode.OK, "Healthy");
        await AssertHealthAsync(client, "/health/ready", HttpStatusCode.ServiceUnavailable, "Unhealthy");
    }

    /// <summary>Module schemas are migrated in the background. The timeout only ends a broken test.</summary>
    private static async Task WaitUntilReadyAsync(HttpClient client)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            using var response = await client.GetAsync(
                new Uri("/health/ready", UriKind.Relative),
                TestContext.Current.CancellationToken);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return;
            }

            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The host did not become ready.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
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
