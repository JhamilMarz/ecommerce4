using System.Diagnostics;
using System.Net;
using System.Threading.Channels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Platform.Host.Tests;

public sealed class ErrorLogStartupTests(HostFactory factory, PostgresFixture postgres)
    : IClassFixture<HostFactory>
{
    private const string InitializerCategory = "ErrorLogSchemaInitializer";

    [Fact]
    public async Task Should_StartAndWarn_When_ConnectionStringIsMissing()
    {
        using var logs = new WarningLoggerProvider();
        await using var host = WithOps(string.Empty, logs);

        await AssertAnswersAsync(host);

        var warning = await logs.WarningFromAsync(InitializerCategory);
        Assert.Contains("Ops", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_StartAndWarn_When_OpsDatabaseIsDown()
    {
        using var logs = new WarningLoggerProvider();

        // Nothing listens on port 1, so the connection is refused at once.
        await using var host = WithOps("Host=127.0.0.1;Port=1;Database=ops;Username=ops;Timeout=2", logs);

        await AssertAnswersAsync(host);

        var warning = await logs.WarningFromAsync(InitializerCategory);
        Assert.Contains("unavailable", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_CreateErrorLogTable_When_HostStarts()
    {
        var connectionString = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        using var logs = new WarningLoggerProvider();
        await using var host = WithOps(connectionString, logs);

        await AssertAnswersAsync(host);

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var command = dataSource.CreateCommand("SELECT to_regclass('diagnostics.error_log') IS NOT NULL");
        var waited = Stopwatch.StartNew();
        while (await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) is not true)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The table was not created at startup.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.False(logs.HasWarningFrom(InitializerCategory));
    }

    private static async Task AssertAnswersAsync(WebApplicationFactory<Program> host)
    {
        using var client = host.CreateClient();
        using var response = await client.GetAsync(
            new Uri("/unknown-route", UriKind.Relative),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private WebApplicationFactory<Program> WithOps(string connectionString, ILoggerProvider logs) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Ops", connectionString);
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
        });

    /// <summary>Captures warnings so a test can wait for one logged in the background.</summary>
    private sealed class WarningLoggerProvider : ILoggerProvider
    {
        private readonly Channel<(string Category, string Message)> _warnings =
            Channel.CreateUnbounded<(string Category, string Message)>();

        private readonly List<string> _categories = [];

        public ILogger CreateLogger(string categoryName) => new WarningLogger(categoryName, this);

        /// <summary>Waits for a warning of the category. The timeout only ends a broken test.</summary>
        public async Task<string> WarningFromAsync(string categorySuffix)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            await foreach (var (category, message) in _warnings.Reader.ReadAllAsync(timeout.Token))
            {
                if (category.EndsWith(categorySuffix, StringComparison.Ordinal))
                {
                    return message;
                }
            }

            throw new InvalidOperationException("The log ended without the warning.");
        }

        public bool HasWarningFrom(string categorySuffix)
        {
            lock (_categories)
            {
                return _categories.Exists(c => c.EndsWith(categorySuffix, StringComparison.Ordinal));
            }
        }

        public void Dispose() => _warnings.Writer.TryComplete();

        private void Add(string category, string message)
        {
            lock (_categories)
            {
                _categories.Add(category);
            }

            _warnings.Writer.TryWrite((category, message));
        }

        private sealed class WarningLogger(string category, WarningLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Warning)
                {
                    provider.Add(category, formatter(state, exception));
                }
            }
        }
    }
}
