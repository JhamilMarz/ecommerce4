using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Platform.Keycloak.Tests;

internal sealed class AdminClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

/// <summary>A request as the stub received it.</summary>
internal sealed record SentRequest(HttpMethod Method, string Url, string? Authorization, string? Body);

internal sealed class StubHandler(
    Func<SentRequest, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public ConcurrentQueue<SentRequest> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var sent = new SentRequest(
            request.Method,
            request.RequestUri!.AbsoluteUri,
            request.Headers.Authorization?.ToString(),
            request.Content is null ? null : await ReadWithoutBufferingAsync(request.Content, cancellationToken));
        Requests.Enqueue(sent);
        return await respond(sent, cancellationToken);
    }

    // Like a socket: writes the content out. ReadAsStringAsync would buffer it and hide a body that cannot be resent.
    private static async Task<string> ReadWithoutBufferingAsync(HttpContent content, CancellationToken cancellationToken)
    {
        using var wire = new MemoryStream();
        await content.CopyToAsync(wire, cancellationToken);
        return Encoding.UTF8.GetString(wire.ToArray());
    }
}

/// <summary>A body that can be read only once: forward-only, no length.</summary>
internal sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
{
    public override bool CanSeek => false;
}

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Lines);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            lines.Enqueue($"{category}: {Describe(state)}");
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            lines.Enqueue($"{category}: {formatter(state, exception)} {Describe(state)} {exception}");

        // Structured values too: a provider can write them even if the message does not.
        private static string Describe<TState>(TState state) =>
            state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? string.Join(';', pairs.Select(pair => $"{pair.Key}={pair.Value}"))
                : state?.ToString() ?? string.Empty;
    }
}

/// <summary>Container with the client registered and both primary handlers replaced by stubs.</summary>
internal sealed class KeycloakTestApp : IDisposable
{
    public const string StubCredential = "stub-credential-value";

    private readonly ServiceProvider _provider;
    private int _issued;

    public KeycloakTestApp()
    {
        RespondToToken = (_, _) => Task.FromResult(IssueToken());
        RespondToAdmin = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        TokenEndpoint = new StubHandler((request, ct) => RespondToToken(request, ct));
        AdminApi = new StubHandler((request, ct) => RespondToAdmin(request, ct));

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Platform:Keycloak:BaseUrl"] = "http://keycloak:8080/auth/",
                ["Platform:Keycloak:Realm"] = "platform",
                ["Platform:Keycloak:ClientId"] = "platform-api",
                ["Platform:Keycloak:ClientSecret"] = StubCredential,
            })
            .Build());
        // Development: the stub Keycloak is reached over http.
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = Environments.Development });
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs));
        services.AddSingleton<TimeProvider>(Time);
        services.AddKeycloakAdminClient<AdminClient>().ConfigurePrimaryHttpMessageHandler(() => AdminApi);
        services.AddHttpClient(KeycloakTokenCache.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => TokenEndpoint);
        _provider = services.BuildServiceProvider();
    }

    public FakeTimeProvider Time { get; } = new();

    public CapturingLoggerProvider Logs { get; } = new();

    public StubHandler TokenEndpoint { get; }

    public StubHandler AdminApi { get; }

    public Func<SentRequest, CancellationToken, Task<HttpResponseMessage>> RespondToToken { get; set; }

    public Func<SentRequest, CancellationToken, Task<HttpResponseMessage>> RespondToAdmin { get; set; }

    public HttpClient Client => _provider.GetRequiredService<AdminClient>().Http;

    public HttpResponseMessage IssueToken() =>
        Json($$"""{"access_token":"stub-token-{{Interlocked.Increment(ref _issued)}}","expires_in":300}""");

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public void Dispose() => _provider.Dispose();
}
