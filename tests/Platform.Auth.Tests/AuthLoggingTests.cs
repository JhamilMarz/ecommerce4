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

    public void Dispose() => _issuer.Dispose();

    /// <summary>Keeps every message, scope and exception of every level.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _entries = new();

        public string Text => string.Join('\n', _entries);

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider provider) : ILogger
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
                provider._entries.Enqueue(formatter(state, exception) + exception);
            }
        }
    }
}
