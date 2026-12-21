using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Platform.Testing;

namespace Platform.Web.Tests;

public sealed class HealthTests(PostgresFixture postgres)
{
    // Nothing listens on port 1, so the connection is refused at once.
    private const string Down = "Host=127.0.0.1;Port=1;Database=secretdb;Username=secretuser";

    [Fact]
    public async Task Live_EveryDatabaseDown_Returns200()
    {
        await using var app = await StartAsync(Down, Down);

        await AssertHealthAsync(app, "/health/live", HttpStatusCode.OK, "Healthy");
    }

    [Fact]
    public async Task Ready_BothDatabasesAnswer_Returns200Healthy()
    {
        var required = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        var ops = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var app = await StartAsync(required, ops);

        await AssertHealthAsync(app, "/health/ready", HttpStatusCode.OK, "Healthy");
    }

    [Theory]
    [InlineData(Down)]
    [InlineData("")]
    [InlineData("not a connection string")]
    public async Task Ready_RequiredDatabaseUnavailable_Returns503Unhealthy(string required)
    {
        var ops = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var app = await StartAsync(required, ops);

        await AssertHealthAsync(app, "/health/ready", HttpStatusCode.ServiceUnavailable, "Unhealthy");
    }

    [Theory]
    [InlineData(Down)]
    [InlineData("")]
    public async Task Ready_OnlyOpsUnavailable_Returns200Degraded(string ops)
    {
        var required = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var app = await StartAsync(required, ops);

        await AssertHealthAsync(app, "/health/ready", HttpStatusCode.OK, "Degraded");
    }

    [Fact]
    public async Task Ready_RequiredDatabaseNeverAnswers_Returns503WithinTimeout()
    {
        using var listener = StartSilentServer(out var silent);
        await using var app = await StartAsync(silent, string.Empty);
        var waited = Stopwatch.StartNew();

        await AssertHealthAsync(app, "/health/ready", HttpStatusCode.ServiceUnavailable, "Unhealthy");

        Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), $"The check took {waited.Elapsed}.");
    }

    [Fact]
    public async Task Ready_OnlyOpsNeverAnswers_Returns200Degraded()
    {
        var required = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        using var listener = StartSilentServer(out var silent);
        await using var app = await StartAsync(required, silent);

        await AssertHealthAsync(app, "/health/ready", HttpStatusCode.OK, "Degraded");
    }

    [Fact]
    public async Task Registrations_DatabaseChecks_TimeOutWithinThreeSeconds()
    {
        await using var app = await StartAsync(Down, Down);

        var registrations = app.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        Assert.Equal(2, registrations.Count);
        Assert.All(registrations, r => Assert.InRange(r.Timeout, TimeSpan.FromTicks(1), TimeSpan.FromSeconds(3)));
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Endpoints_AnyState_AreAnonymousAndNotCached(string path)
    {
        await using var app = await StartAsync(Down, Down);
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(
            new Uri(path, UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(response.Headers.CacheControl?.NoCache);
        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == path);
        Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
    }

    // Accepts the TCP connection (backlog) and never says a word.
    private static TcpListener StartSilentServer(out string connectionString)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        connectionString = $"Host=127.0.0.1;Port={port};Username=u;Timeout=60";
        return listener;
    }

    private static Task<WebApplication> StartAsync(string required, string ops) =>
        TestApp.StartAsync(
            _ => { },
            configure: builder =>
            {
                builder.Configuration["ConnectionStrings:Main"] = required;
                builder.Configuration["ConnectionStrings:Ops"] = ops;
                builder.Services.AddRequiredDatabase("Main");
                builder.Services.AddRequiredDatabase("Main");
            });

    private static async Task AssertHealthAsync(
        WebApplication app,
        string path,
        HttpStatusCode status,
        string body)
    {
        using var client = app.GetTestClient();
        using var response = await client.GetAsync(
            new Uri(path, UriKind.Relative),
            TestContext.Current.CancellationToken);

        // The whole body: no host names, connection data or exception messages.
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
