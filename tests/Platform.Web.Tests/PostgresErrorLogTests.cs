using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Testing;
using Platform.Web.ErrorLog;
using Platform.Web.Logging;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Platform.Web.Tests;

public sealed class PostgresErrorLogTests(PostgresFixture postgres)
{
    private const string Secret = "secret-exception-message";

    [Fact]
    public async Task Schema_CreatedInParallel_HasDocumentedColumnsAndIndexes()
    {
        var connectionString = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var dataSource = NpgsqlDataSource.Create(connectionString);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            ErrorLogSchema.EnsureCreatedAsync(dataSource, TestContext.Current.CancellationToken)));
        await ErrorLogSchema.EnsureCreatedAsync(dataSource, TestContext.Current.CancellationToken);

        var columns = await QueryAsync(
            dataSource,
            """
            SELECT column_name, data_type FROM information_schema.columns
            WHERE table_schema = 'diagnostics' AND table_name = 'error_log' ORDER BY ordinal_position
            """,
            r => $"{r.GetString(0)}:{r.GetString(1)}");
        Assert.Equal(
            [
                "id:uuid", "occurred_at:timestamp with time zone", "service:text", "trace_id:text",
                "tenant_id:uuid", "user_id:uuid", "code:text", "method:text", "path:text",
                "exception_type:text", "message:text", "stack_trace:text",
            ],
            columns);

        var indexes = await QueryAsync(
            dataSource,
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'diagnostics' AND tablename = 'error_log'",
            r => r.GetString(0));
        Assert.Contains(indexes, i => i.EndsWith("(trace_id)", StringComparison.Ordinal));
        Assert.Contains(indexes, i => i.EndsWith("(occurred_at)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Store_Batch_StoresEveryEntryWithParameters()
    {
        var connectionString = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var store = CreateStore(connectionString);
        var at = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var tenant = Guid.NewGuid();
        ErrorLogEntry[] entries =
        [
            new(Guid.NewGuid(), at, "orders", new string('a', 32), tenant, null, "GENERAL.UNEXPECTED", "GET", "/a", "System.X", "it's'); DROP TABLE diagnostics.error_log; --", "trace"),
            new(Guid.NewGuid(), at.AddSeconds(1), "orders", new string('b', 32), null, null, "JOBS.FAILED", null, null, "System.Y", "two", "trace 2"),
        ];

        await store.StoreAsync(entries, TestContext.Current.CancellationToken);

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var rows = await QueryAsync(
            dataSource,
            "SELECT trace_id, tenant_id, method, path, message, occurred_at FROM diagnostics.error_log ORDER BY occurred_at",
            r => (
                TraceId: r.GetString(0),
                Tenant: r.IsDBNull(1) ? (Guid?)null : r.GetGuid(1),
                Method: r.IsDBNull(2) ? null : r.GetString(2),
                Path: r.IsDBNull(3) ? null : r.GetString(3),
                Message: r.GetString(4),
                At: r.GetFieldValue<DateTimeOffset>(5)));
        Assert.Equal(2, rows.Count);
        Assert.Equal((new string('a', 32), (Guid?)tenant, "GET", "/a", entries[0].Message, at), rows[0]);
        Assert.Equal((new string('b', 32), (Guid?)null, (string?)null, (string?)null, "two", at.AddSeconds(1)), rows[1]);
    }

    [Fact]
    public async Task Store_NoConnectionString_DiscardsEntries()
    {
        await using var store = CreateStore(null);

        await store.StoreAsync([], TestContext.Current.CancellationToken);
        await store.EnsureSchemaAsync(TestContext.Current.CancellationToken);

        Assert.False(store.IsConfigured);
    }

    [Fact]
    public async Task Store_ConnectionStringAsksForErrorDetail_KeepsItOff()
    {
        await using var store = CreateStore("Host=localhost;Database=ops;Username=ops;Include Error Detail=true");

        var builder = new NpgsqlConnectionStringBuilder(store.ConnectionString);

        Assert.False(builder.IncludeErrorDetail);
        Assert.Equal("orders", builder.ApplicationName);
    }

    [Fact]
    public async Task Request_Throws_StoresOneRowWithResponseTraceId()
    {
        var connectionString = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var app = await StartAppAsync(connectionString);
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(Relative("/throw?q=1"), TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        using var body = JsonDocument.Parse(text);
        var traceId = body.RootElement.GetProperty("traceId").GetString()!;
        var row = Assert.Single(await ReadRowsAsync(connectionString));
        Assert.Equal(32, row.TraceId.Length);
        Assert.Contains(row.TraceId, traceId, StringComparison.Ordinal);
        Assert.Equal("billing", row.Service);
        Assert.Equal("GENERAL.UNEXPECTED", row.Code);
        Assert.Equal("GET", row.Method);
        Assert.Equal("/throw", row.Path);
        Assert.Equal(typeof(InvalidOperationException).FullName, row.ExceptionType);
        Assert.Equal(Secret, row.Message);
        Assert.Contains(nameof(PostgresErrorLogTests), row.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_ClientErrorOrAborted_StoresNoRow()
    {
        var connectionString = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await StartAppAsync(
            connectionString,
            outer: async (context, next) =>
            {
                try
                {
                    await next(context);
                }
                finally
                {
                    if (context.Request.Path == "/slow")
                    {
                        finished.SetResult();
                    }
                }
            },
            map: endpoints => endpoints.MapGet("/slow", async (CancellationToken cancellationToken) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }));
        await WaitForTableAsync(connectionString);
        using var client = app.GetTestClient();

        using (var notFound = await client.GetAsync(Relative("/unknown"), TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        }

        using (var content = new StringContent("{ not json", Encoding.UTF8, "application/json"))
        using (var invalid = await client.PostAsync(Relative("/items"), content, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        using (var abort = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            var request = client.GetAsync(Relative("/slow"), abort.Token);
            await started.Task.WaitAsync(TestContext.Current.CancellationToken);
            await abort.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }

        await app.StopAsync(TestContext.Current.CancellationToken);

        Assert.Empty(await ReadRowsAsync(connectionString));
    }

    [Fact]
    public async Task Request_DatabaseBackAfterStartup_CreatesTableAndStoresRow()
    {
        var existing = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        var database = $"test_{Guid.NewGuid():N}";
        var connectionString = new NpgsqlConnectionStringBuilder(existing) { Database = database }.ConnectionString;
        using var logs = new WarningLoggerProvider();
        await using var app = await StartAppAsync(connectionString, logs: logs);

        // The database does not exist yet: the startup check fails with a warning and the service runs on.
        var warning = await logs.WarningFromAsync(nameof(ErrorLogSchemaInitializer));
        Assert.Contains("unavailable", warning, StringComparison.Ordinal);
        using var client = app.GetTestClient();
        using (var down = await client.GetAsync(Relative("/unknown"), TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, down.StatusCode);
        }

        await using (var dataSource = NpgsqlDataSource.Create(existing))
        await using (var command = dataSource.CreateCommand($"CREATE DATABASE {database}"))
        {
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        using var response = await client.GetAsync(Relative("/throw"), TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(Secret, Assert.Single(await ReadRowsAsync(connectionString)).Message);
    }

    private static PostgresErrorLogStore CreateStore(string? connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Ops"] = connectionString })
            .Build();
        return new PostgresErrorLogStore(configuration, new PlatformService("orders"));
    }

    private static Task<WebApplication> StartAppAsync(
        string connectionString,
        ILoggerProvider? logs = null,
        Func<HttpContext, RequestDelegate, Task>? outer = null,
        Action<IEndpointRouteBuilder>? map = null) =>
        TestApp.StartAsync(
            endpoints =>
            {
                endpoints.MapGet("/throw", string () => throw new InvalidOperationException(Secret));
                endpoints.MapPost("/items", (Item item) => Results.Ok(item));
                map?.Invoke(endpoints);
            },
            logs: logs,
            outer: outer,
            configure: builder =>
            {
                builder.Configuration["ConnectionStrings:Ops"] = connectionString;
                builder.Configuration["Platform:ServiceName"] = "billing";
            });

    /// <summary>Waits until the service has created the table at startup, in the background.</summary>
    private static async Task WaitForTableAsync(string connectionString)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while ((await QueryAsync(dataSource, "SELECT to_regclass('diagnostics.error_log') IS NOT NULL", r => r.GetBoolean(0)))[0] is false)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The table was not created at startup.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    private static async Task<List<ErrorLogRow>> ReadRowsAsync(string connectionString)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        return await QueryAsync(
            dataSource,
            """
            SELECT service, trace_id, code, method, path, exception_type, message, stack_trace
            FROM diagnostics.error_log
            """,
            r => new ErrorLogRow(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetString(6),
                r.GetString(7)));
    }

    private static async Task<List<T>> QueryAsync<T>(
        NpgsqlDataSource dataSource,
        string sql,
        Func<NpgsqlDataReader, T> read)
    {
        await using var command = dataSource.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(read(reader));
        }

        return rows;
    }

    private static Uri Relative(string path) => new(path, UriKind.Relative);

    private sealed record Item(string Name);

    private sealed record ErrorLogRow(
        string Service,
        string TraceId,
        string Code,
        string Method,
        string Path,
        string ExceptionType,
        string Message,
        string StackTrace);
}

/// <summary>Captures warnings so a test can wait for one logged in the background.</summary>
internal sealed class WarningLoggerProvider : ILoggerProvider
{
    private readonly Channel<(string Category, string Message)> _warnings =
        Channel.CreateUnbounded<(string Category, string Message)>();

    public ILogger CreateLogger(string categoryName) => new WarningLogger(categoryName, _warnings.Writer);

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

    public void Dispose() => _warnings.Writer.TryComplete();

    private sealed class WarningLogger(string category, ChannelWriter<(string Category, string Message)> warnings)
        : ILogger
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
                warnings.TryWrite((category, formatter(state, exception)));
            }
        }
    }
}
