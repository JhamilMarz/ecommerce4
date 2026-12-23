using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Platform.Testing;

namespace Platform.Auth.Tests;

public sealed class AuthLoggingTests : IDisposable
{
    private readonly FakeJwtIssuer _issuer = new();

    [Fact]
    public async Task Should_NotLogTokensOrClaimValues_When_RequestsAreAuthenticated()
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs);
        var userId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var roleId = Guid.NewGuid();
        var claims = new Dictionary<string, object> { ["sub"] = userId.ToString() };
        string[] tokens =
        [
            _issuer.CreateTenantUserToken(userId, "acme-tenant", tenantId, [roleId]),
            _issuer.CreateExpiredToken(claims),
            _issuer.CreateTokenSignedByOtherKey(claims),
            _issuer.CreateTokenWithWrongIssuer(claims),
            _issuer.CreateTokenWithWrongAudience(claims),
        ];

        foreach (var token in tokens)
        {
            using var allowed = await AuthenticationTests.SendAsync(app, AuthTestApp.ClaimsPath, token);
            using var forbidden = await AuthenticationTests.SendAsync(app, AuthTestApp.ForbiddenPath, token);
        }

        var logged = logs.Text;
        Assert.NotEmpty(logged);

        // User and tenant ids are allowed in log scopes (E03-T004); nothing else from the claims is.
        string[] secrets = [roleId.ToString(), "acme-tenant"];
        foreach (var secret in secrets.Concat(tokens.SelectMany(t => t.Split('.'))))
        {
            Assert.DoesNotContain(secret, logged, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(AuthTestApp.ClaimsPath)]
    [InlineData(AuthTestApp.AnonymousPath)]
    public async Task Should_LogOneEntryWithFailureType_When_TokenIsRejected(string path)
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs, allLevels: false);
        var token = _issuer.CreateExpiredToken(new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString() });
        logs.Clear();

        using var response = await AuthenticationTests.SendAsync(app, path, token);

        var entry = Assert.Single(logs.Entries);
        Assert.Contains("SecurityTokenExpiredException", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_LogOwnReason_When_TokenSubjectIsNotAGuid()
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs, allLevels: false);
        var token = _issuer.CreateToken(new Dictionary<string, object> { ["sub"] = "someone", ["typ"] = "Bearer" });
        logs.Clear();

        using var response = await AuthenticationTests.SendAsync(app, AuthTestApp.ClaimsPath, token);

        var entry = Assert.Single(logs.Entries);
        Assert.Contains("Invalid subject", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_LogOneEntryWithIds_When_AccessIsDenied()
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs, allLevels: false);
        var userId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var token = _issuer.CreateTenantUserToken(userId, "acme", tenantId, []);
        logs.Clear();

        using var response = await AuthenticationTests.SendAsync(app, AuthTestApp.ForbiddenPath, token);

        var entry = Assert.Single(logs.Entries);
        Assert.Contains(userId.ToString(), entry, StringComparison.Ordinal);
        Assert.Contains(tenantId.ToString(), entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_LogOneEntry_When_RequestHasNoToken()
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs, allLevels: false);
        logs.Clear();

        using var response = await AuthenticationTests.SendAsync(app, AuthTestApp.ClaimsPath, null);

        var entry = Assert.Single(logs.Entries);
        Assert.Contains("MissingToken", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_NotLogPathData_When_RequestIsRefused()
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs, allLevels: false);
        var token = _issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", Guid.NewGuid(), []);
        const string path = "/forbidden/jane-doe?email=jane%40example.test";
        logs.Clear();

        using var forbidden = await AuthenticationTests.SendAsync(app, path, token);
        using var rejected = await AuthenticationTests.SendAsync(app, path, "not-a-token");
        using var missing = await AuthenticationTests.SendAsync(app, path, null);

        Assert.Equal(3, logs.Entries.Count);
        Assert.Contains(AuthTestApp.ForbiddenItemRoute, logs.Text, StringComparison.Ordinal);
        string[] secrets = ["jane", "example.test", "not-a-token", "acme"];
        foreach (var secret in secrets.Concat(token.Split('.')))
        {
            Assert.DoesNotContain(secret, logs.Text, StringComparison.Ordinal);
        }
    }

    public void Dispose() => _issuer.Dispose();

    /// <summary>Keeps every message, scope and exception of every level.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _entries = new();

        public string Text => string.Join('\n', _entries);

        private readonly ConcurrentQueue<string> _messages = new();

        /// <summary>Messages only, without scopes.</summary>
        public ConcurrentQueue<string> Entries => _messages;

        public void Clear()
        {
            _entries.Clear();
            _messages.Clear();
        }

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
            {
                provider._entries.Enqueue(state.ToString() ?? string.Empty);
                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var message = formatter(state, exception) + exception;
                provider._entries.Enqueue(message);

                // The error log warns in the background, at startup, that these hosts have no database.
                if (!category.StartsWith("Platform.Web.ErrorLog", StringComparison.Ordinal))
                {
                    provider._messages.Enqueue(message);
                }
            }
        }
    }
}
