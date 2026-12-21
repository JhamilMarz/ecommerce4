using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Testing;
using Platform.Web;
using Platform.Web.ErrorLog;

namespace Platform.Auth.Tests;

public sealed class RequestIdentityTests : IDisposable
{
    private const string LogPath = "/log";
    private const string BoomPath = "/boom";
    private const string AnonymousLogPath = "/anonymous-log";
    private const string AnonymousBoomPath = "/anonymous-boom";

    private readonly FakeJwtIssuer _issuer = new();

    [Fact]
    public async Task Should_ScopeTenantAndUser_When_RequestIsAuthenticated()
    {
        using var logs = new ScopeCapturingProvider();
        var errors = new CapturingErrorLog();
        await using var app = await StartAsync(logs, errors);
        var userId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();

        using var _ = await AuthenticationTests.SendAsync(
            app, LogPath, _issuer.CreateTenantUserToken(userId, "acme", tenantId));

        var scope = Assert.Single(logs.Scopes);
        Assert.Equal(tenantId, scope["TenantId"]);
        Assert.Equal(userId, scope["UserId"]);
    }

    [Fact]
    public async Task Should_ScopeOnlyUser_When_UserHasNoTenant()
    {
        using var logs = new ScopeCapturingProvider();
        var errors = new CapturingErrorLog();
        await using var app = await StartAsync(logs, errors);
        var userId = Guid.NewGuid();

        using var _ = await AuthenticationTests.SendAsync(app, LogPath, _issuer.CreatePlatformAdminToken(userId));

        var scope = Assert.Single(logs.Scopes);
        Assert.Equal(userId, scope["UserId"]);
        Assert.False(scope.ContainsKey("TenantId"));
    }

    [Fact]
    public async Task Should_NotScopeIds_When_RequestIsAnonymous()
    {
        using var logs = new ScopeCapturingProvider();
        var errors = new CapturingErrorLog();
        await using var app = await StartAsync(logs, errors);

        using var _ = await AuthenticationTests.SendAsync(app, AnonymousLogPath, null);

        var scope = Assert.Single(logs.Scopes);
        Assert.False(scope.ContainsKey("TenantId"));
        Assert.False(scope.ContainsKey("UserId"));
    }

    [Fact]
    public async Task Should_RecordTenantAndUser_When_AuthenticatedRequestThrows()
    {
        using var logs = new ScopeCapturingProvider();
        var errors = new CapturingErrorLog();
        await using var app = await StartAsync(logs, errors);
        var userId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();

        using var _ = await AuthenticationTests.SendAsync(
            app, BoomPath, _issuer.CreateTenantUserToken(userId, "acme", tenantId));

        var error = Assert.Single(errors.Errors);
        Assert.Equal(tenantId, error.TenantId);
        Assert.Equal(userId, error.UserId);
    }

    [Fact]
    public async Task Should_RecordNoIds_When_AnonymousRequestThrows()
    {
        using var logs = new ScopeCapturingProvider();
        var errors = new CapturingErrorLog();
        await using var app = await StartAsync(logs, errors);

        using var _ = await AuthenticationTests.SendAsync(app, AnonymousBoomPath, null);

        var error = Assert.Single(errors.Errors);
        Assert.Null(error.TenantId);
        Assert.Null(error.UserId);
    }

    public void Dispose() => _issuer.Dispose();

    private async Task<WebApplication> StartAsync(ILoggerProvider logs, IErrorLog errors)
    {
        var builder = AuthTestApp.CreateBuilder();
        builder.Logging.AddProvider(logs);
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.Services.TrustFakeJwtIssuer(_issuer);
        builder.Services.AddSingleton(errors);

        var app = builder.Build();
        app.UsePlatformWeb();
        app.UsePlatformAuth();
        app.MapGet(LogPath, static (ILoggerFactory f) => Log(f));
        app.MapGet(AnonymousLogPath, static (ILoggerFactory f) => Log(f)).AllowAnonymous();
        app.MapGet(BoomPath, static () => Boom());
        app.MapGet(AnonymousBoomPath, static () => Boom()).AllowAnonymous();

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static Ok Log(ILoggerFactory factory)
    {
        factory.CreateLogger("Test.Endpoint").Log(LogLevel.Information, default, "marker", null, static (s, _) => s);
        return TypedResults.Ok();
    }

    private static IResult Boom() => throw new InvalidOperationException("boom");

    private sealed class CapturingErrorLog : IErrorLog
    {
        private readonly ConcurrentQueue<UnexpectedError> _errors = new();

        public IReadOnlyCollection<UnexpectedError> Errors => _errors;

        public void Record(UnexpectedError unexpectedError) => _errors.Enqueue(unexpectedError);
    }

    /// <summary>Keeps the scope values active while the "marker" message is logged.</summary>
    private sealed class ScopeCapturingProvider : ILoggerProvider, ISupportExternalScope
    {
        private readonly ConcurrentQueue<Dictionary<string, object?>> _scopes = new();
        private IExternalScopeProvider _provider = new LoggerExternalScopeProvider();

        public IReadOnlyCollection<Dictionary<string, object?>> Scopes => _scopes;

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _provider = scopeProvider;

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ScopeCapturingProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => owner._provider.Push(state);

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (category != "Test.Endpoint")
                {
                    return;
                }

                var values = new Dictionary<string, object?>();
                owner._provider.ForEachScope(
                    static (scope, dict) =>
                    {
                        if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
                        {
                            foreach (var (key, value) in pairs)
                            {
                                dict[key] = value;
                            }
                        }
                    },
                    values);
                owner._scopes.Enqueue(values);
            }
        }
    }
}
