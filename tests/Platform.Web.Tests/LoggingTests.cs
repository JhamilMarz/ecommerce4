using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Platform.Web.ErrorLog;
using Platform.Web.Logging;

namespace Platform.Web.Tests;

public sealed partial class LoggingTests
{
    [Fact]
    public async Task Should_WriteOneJsonLineWithCorrelation_When_LoggingDuringRequest()
    {
        using var logs = new JsonLoggerProvider();
        await using var app = await StartAsync(logs, endpoints => endpoints.MapGet("/log/{name}", (ILogger<LoggingTests> logger) =>
        {
            LogMarker(logger);
            return Results.Ok();
        }));

        await GetAsync(app, "/log/jane-doe?email=jane");

        var line = Assert.Single(logs.Lines, l => l.Contains("marker", StringComparison.Ordinal));
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain("jane", line, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(line);
        Assert.EndsWith("Z", json.RootElement.GetProperty("Timestamp").GetString(), StringComparison.Ordinal);
        Assert.Matches("^[0-9a-f]{32}$", ScopeValue(json, "TraceId"));
        Assert.Matches("^[0-9a-f]{16}$", ScopeValue(json, "SpanId"));
        Assert.Equal(app.Services.GetRequiredService<PlatformService>().Name, ScopeValue(json, "Service"));
        Assert.Equal(app.Environment.ApplicationName, ScopeValue(json, "Service"));
    }

    [Fact]
    public async Task Should_UseConfiguredName_When_BackgroundWorkOpensServiceScope()
    {
        using var logs = new JsonLoggerProvider();
        await using var app = await StartAsync(
            logs,
            _ => { },
            builder => builder.Configuration["Platform:ServiceName"] = "billing");
        var logger = app.Services.GetRequiredService<ILogger<LoggingTests>>();

        using (app.Services.GetRequiredService<PlatformService>().BeginLogScope(logger))
        {
            LogMarker(logger);
        }

        using var json = JsonDocument.Parse(Assert.Single(logs.Lines, l => l.Contains("marker", StringComparison.Ordinal)));
        Assert.Equal("billing", ScopeValue(json, "Service"));
    }

    [Fact]
    public async Task Should_CarryServiceScope_When_FirstMiddlewareLogs()
    {
        using var logs = new JsonLoggerProvider();
        await using var app = await StartAsync(logs, _ => { });
        var logger = app.Services.GetRequiredService<ILogger<LoggingTests>>();
        var pipeline = new RecordingApplicationBuilder(app.Services);
        pipeline.UsePlatformWeb();
        var first = pipeline.Middleware[0](_ =>
        {
            LogMarker(logger);
            return Task.CompletedTask;
        });

        await first(new DefaultHttpContext { RequestServices = app.Services });

        using var json = JsonDocument.Parse(Assert.Single(logs.Lines, l => l.Contains("marker", StringComparison.Ordinal)));
        Assert.Equal(app.Environment.ApplicationName, ScopeValue(json, "Service"));
    }

    [Fact]
    public async Task Should_LogTypeAndStackWithoutMessage_When_ExceptionIsUnhandled()
    {
        using var logs = new JsonLoggerProvider();
        await using var app = await StartAsync(
            logs,
            endpoints => endpoints.MapGet("/boom", (Func<string>)(() => throw new InvalidOperationException("jane@example.com"))));

        await GetAsync(app, "/boom");

        var line = Assert.Single(logs.Lines, l => l.Contains("Unhandled", StringComparison.Ordinal));
        Assert.DoesNotContain("jane@example.com", line, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException", line, StringComparison.Ordinal);
        Assert.Contains("LoggingTests", line, StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Lines, l => l.Contains("jane@example.com", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, 200)]
    [InlineData(true, 500)]
    public async Task Should_WarnOnceWithRouteTemplate_When_RequestIsSlow(bool fails, int status)
    {
        using var logs = new JsonLoggerProvider();
        var time = new ManualTimeProvider();
        await using var app = await StartAsync(
            logs,
            endpoints => endpoints.MapGet("/people/{name}", (string name) =>
            {
                time.Advance(TimeSpan.FromMilliseconds(1500));
                return fails ? throw new InvalidOperationException("failure") : Results.Ok();
            }),
            builder => builder.Services.AddSingleton<TimeProvider>(time));

        await GetAsync(app, "/people/jane-doe?email=jane");

        var line = Assert.Single(logs.Lines, l => l.Contains("Slow request", StringComparison.Ordinal));
        Assert.DoesNotContain("jane", line, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(line);
        Assert.Equal("Warning", json.RootElement.GetProperty("LogLevel").GetString());
        var state = json.RootElement.GetProperty("State");
        Assert.Equal("GET", state.GetProperty("Method").GetString());
        Assert.Equal("/people/{name}", state.GetProperty("Route").GetString());
        Assert.Equal(status, state.GetProperty("StatusCode").GetInt32());
        Assert.Equal(1500, state.GetProperty("ElapsedMilliseconds").GetInt64());
        Assert.Matches("^[0-9a-f]{32}$", ScopeValue(json, "TraceId"));
        Assert.NotEmpty(ScopeValue(json, "Service"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Should_WarnWithIdentityOfUser_When_RequestIsSlow(bool authenticated)
    {
        using var logs = new JsonLoggerProvider();
        var time = new ManualTimeProvider();
        var identity = authenticated ? new RequestIdentity(Guid.NewGuid(), Guid.NewGuid()) : default;
        await using var app = await StartAsync(
            logs,
            endpoints => endpoints.MapGet("/work", () => time.Advance(TimeSpan.FromMilliseconds(1500))),
            builder => builder.Services
                .AddSingleton<IRequestIdentitySource>(new FixedIdentitySource(identity))
                .AddSingleton<TimeProvider>(time));

        await GetAsync(app, "/work");

        var line = Assert.Single(logs.Lines, l => l.Contains("Slow request", StringComparison.Ordinal));
        if (authenticated)
        {
            using var json = JsonDocument.Parse(line);
            Assert.Equal(identity.TenantId.ToString(), ScopeValue(json, "TenantId"));
            Assert.Equal(identity.UserId.ToString(), ScopeValue(json, "UserId"));
        }
        else
        {
            Assert.DoesNotContain("TenantId", line, StringComparison.Ordinal);
            Assert.DoesNotContain("UserId", line, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null, 1000, false)]
    [InlineData("00:00:02", 1500, false)]
    [InlineData("00:00:00.100", 200, true)]
    public async Task Should_UseThresholdFromOptions_When_MeasuringRequest(string? threshold, int elapsed, bool warns)
    {
        using var logs = new JsonLoggerProvider();
        var time = new ManualTimeProvider();
        await using var app = await StartAsync(
            logs,
            endpoints => endpoints.MapGet("/work", () => time.Advance(TimeSpan.FromMilliseconds(elapsed))),
            builder =>
            {
                if (threshold is not null)
                {
                    builder.Configuration["Platform:RequestLogging:SlowRequestThreshold"] = threshold;
                }

                builder.Services.AddSingleton<TimeProvider>(time);
            });

        await GetAsync(app, "/work");

        Assert.Equal(warns, logs.Lines.Any(l => l.Contains("Slow request", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Should_WriteNoInformationLine_When_RequestIsNormal()
    {
        using var logs = new JsonLoggerProvider();

        // With another store the background schema initializer stays silent; its warning could arrive at any time.
        // The manual clock keeps a busy machine from causing a slow request warning.
        await using var app = await StartAsync(
            logs,
            endpoints => endpoints.MapGet("/ok", () => Results.Ok()),
            builder => builder.Services
                .AddSingleton<IErrorLogStore>(new FakeErrorLogStore())
                .AddSingleton<TimeProvider>(new ManualTimeProvider()));

        await GetAsync(app, "/ok");

        Assert.Empty(logs.Lines);
    }

    [Fact]
    public async Task Should_SendTraceparentWithSameTraceId_When_CallingOutDuringRequest()
    {
        await using var downstream = WebApplication.CreateSlimBuilder().Build();
        downstream.Urls.Add("http://127.0.0.1:0");
        downstream.MapGet("/", (HttpRequest request) => request.Headers.TraceParent.ToString());
        await downstream.StartAsync(TestContext.Current.CancellationToken);
        var address = new Uri(downstream.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var logs = new JsonLoggerProvider();
        await using var app = await StartAsync(logs, endpoints => endpoints.MapGet("/call", async (CancellationToken token) =>
        {
            using var outgoing = new HttpClient();
            var traceparent = await outgoing.GetStringAsync(address, token);
            return $"{Activity.Current!.TraceId.ToHexString()}|{traceparent}";
        }));

        var parts = (await GetAsync(app, "/call")).Split('|');

        Assert.StartsWith($"00-{parts[0]}-", parts[1], StringComparison.Ordinal);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "marker")]
    private static partial void LogMarker(ILogger logger);

    private static async Task<WebApplication> StartAsync(
        JsonLoggerProvider logs,
        Action<Microsoft.AspNetCore.Routing.IEndpointRouteBuilder> map,
        Action<WebApplicationBuilder>? configure = null)
    {
        var app = await TestApp.StartAsync(map, logs: logs, configure: configure);
        logs.Formatter = app.Services.GetServices<ConsoleFormatter>().Single(f => f.Name == ConsoleFormatterNames.Json);
        return app;
    }

    private static async Task<string> GetAsync(WebApplication app, string path)
    {
        using var client = app.GetTestClient();
        return await client.GetStringOrEmptyAsync(new Uri(path, UriKind.Relative));
    }

    private static string ScopeValue(JsonDocument line, string key) =>
        line.RootElement.GetProperty("Scopes").EnumerateArray()
            .Where(scope => scope.ValueKind == JsonValueKind.Object && scope.TryGetProperty(key, out _))
            .Select(scope => scope.GetProperty(key).GetString()!)
            .First();

    private sealed class FixedIdentitySource(RequestIdentity identity) : IRequestIdentitySource
    {
        public RequestIdentity Get(HttpContext context) => identity;
    }

    /// <summary>Keeps the middleware in the order it was added, to run one of them alone.</summary>
    private sealed class RecordingApplicationBuilder(IServiceProvider services) : IApplicationBuilder, IEndpointRouteBuilder
    {
        private readonly ApplicationBuilder _inner = new(services);

        public List<Func<RequestDelegate, RequestDelegate>> Middleware { get; } = [];

        public IServiceProvider ApplicationServices
        {
            get => _inner.ApplicationServices;
            set => _inner.ApplicationServices = value;
        }

        public IFeatureCollection ServerFeatures => _inner.ServerFeatures;

        public IDictionary<string, object?> Properties => _inner.Properties;

        public IServiceProvider ServiceProvider => ApplicationServices;

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder Use(Func<RequestDelegate, RequestDelegate> middleware)
        {
            Middleware.Add(middleware);
            return this;
        }

        public IApplicationBuilder New() => _inner.New();

        public IApplicationBuilder CreateApplicationBuilder() => New();

        public RequestDelegate Build() => throw new NotSupportedException();
    }

    /// <summary>Renders each entry with the formatter the console uses, without redirecting the console.</summary>
    private sealed class JsonLoggerProvider : ILoggerProvider, ISupportExternalScope
    {
        private IExternalScopeProvider? _scopes;

        public ConcurrentQueue<string> Lines { get; } = new();

        public ConsoleFormatter? Formatter { get; set; }

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        public ILogger CreateLogger(string categoryName) => new JsonLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class JsonLogger(JsonLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                // Entries written while the host starts have no formatter yet and are not under test.
                using var writer = new StringWriter();
                provider.Formatter?.Write(
                    new LogEntry<TState>(logLevel, category, eventId, state, exception, formatter),
                    provider._scopes,
                    writer);
                if (writer.ToString().TrimEnd() is { Length: > 0 } line)
                {
                    provider.Lines.Enqueue(line);
                }
            }
        }
    }
}

internal static class HttpClientTestExtensions
{
    /// <summary>Reads the body whatever the status is.</summary>
    public static async Task<string> GetStringOrEmptyAsync(this HttpClient client, Uri path)
    {
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }
}
