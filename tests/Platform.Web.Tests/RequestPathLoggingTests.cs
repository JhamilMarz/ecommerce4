using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Web.Tests;

public sealed class RequestPathLoggingTests
{
    // Path values, a query string that binds, one that does not, and a path without an endpoint.
    private static readonly string[] _requests =
    [
        "/people/secret-path?search=secret-query",
        "/people/secret-path?page=secret-unbound",
        "/nowhere/secret-unmatched?search=secret-query",
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Should_LogNoPathValueOrQueryString_When_EveryLevelIsRecorded(bool kestrel)
    {
        using var logs = new EveryLevelLoggerProvider();
        await using (var app = await StartAsync(logs, kestrel))
        {
            using var client = CreateClient(app, kestrel);
            foreach (var request in _requests)
            {
                await client.GetStringOrEmptyAsync(new Uri(request, UriKind.Relative));
            }

            // Waits for the server to finish the requests, and with them their last log lines.
            await app.StopAsync(TestContext.Current.CancellationToken);
        }

        Assert.Contains(logs.Lines, line => line.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal));
        // Joined, so that a failure shows every leaking line in full.
        var leaks = string.Join(
            '\n',
            logs.Lines.Where(line => line.Contains("secret-", StringComparison.OrdinalIgnoreCase)));
        Assert.True(leaks.Length == 0, leaks);
    }

    [Fact]
    public async Task Should_LogNoPathValueOrQueryString_When_RequestLineIsInvalid()
    {
        using var logs = new EveryLevelLoggerProvider();
        await using (var app = await StartAsync(logs, kestrel: true))
        {
            using var client = CreateClient(app, kestrel: true);
            using var connection = new TcpClient();
            await connection.ConnectAsync(
                client.BaseAddress!.Host,
                client.BaseAddress.Port,
                TestContext.Current.CancellationToken);
            var stream = connection.GetStream();
            await stream.WriteAsync(
                "GET /people/secret-path?search=secret query HTTP/1.1\r\nHost: localhost\r\n\r\n"u8.ToArray(),
                TestContext.Current.CancellationToken);
            using var reader = new StreamReader(stream);
            var response = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
            Assert.StartsWith("HTTP/1.1 400", response, StringComparison.Ordinal);

            await app.StopAsync(TestContext.Current.CancellationToken);
        }

        var leaks = string.Join(
            '\n',
            logs.Lines.Where(line => line.Contains("secret", StringComparison.OrdinalIgnoreCase)));
        Assert.True(leaks.Length == 0, leaks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Should_ContinueTheCallersTrace_When_RequestHasTraceparent(bool everyLevel)
    {
        const string traceId = "0af7651916cd43dd8448eb211c80319c";
        using var logs = new EveryLevelLoggerProvider();
        await using var app = await StartAsync(logs, kestrel: false, everyLevel);
        using var client = CreateClient(app, kestrel: false);
        client.DefaultRequestHeaders.Add("traceparent", $"00-{traceId}-b7ad6b7169203331-01");

        var seen = await client.GetStringOrEmptyAsync(new Uri("/trace", UriKind.Relative));

        Assert.Equal(traceId, seen);
    }

    private static Task<WebApplication> StartAsync(
        EveryLevelLoggerProvider logs,
        bool kestrel,
        bool everyLevel = true) =>
        TestApp.StartAsync(
            endpoints =>
            {
                endpoints.MapGet("/people/{name}", (string name, string? search, int? page) => Results.Ok());
                endpoints.MapGet("/trace", () => Activity.Current!.TraceId.ToHexString());
            },
            logs: logs,
            configure: builder =>
            {
                if (everyLevel)
                {
                    // For this provider only, so that the platform's category filters do not apply.
                    builder.Logging.AddFilter<EveryLevelLoggerProvider>(null, LogLevel.Trace);
                }
            },
            kestrel: kestrel);

    private static HttpClient CreateClient(WebApplication app, bool kestrel) => kestrel
        ? new HttpClient
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.First()),
        }
        : app.GetTestClient();

    /// <summary>Category, message, state values and exception of each entry, and each scope.</summary>
    private sealed class EveryLevelLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(EveryLevelLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
            {
                provider.Lines.Enqueue($"{category} scope {Describe(state)}");
                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                provider.Lines.Enqueue(
                    $"{category} [{eventId.Id}] {formatter(state, exception)} {Describe(state)} {exception}");

            private static string Describe<TState>(TState state) =>
                state is IEnumerable<KeyValuePair<string, object?>> values
                    ? string.Join(' ', values)
                    : state?.ToString() ?? string.Empty;
        }
    }
}
