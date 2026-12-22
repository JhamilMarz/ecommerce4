using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Web.ErrorLog;

namespace Platform.Persistence.Tests;

internal sealed record LogEntry(LogLevel Level, string Category, string Message);

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyCollection<LogEntry> Entries => _entries;

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            entries.Enqueue(new LogEntry(logLevel, category, formatter(state, exception)));
    }
}

internal sealed class RecordingErrorLog : IErrorLog
{
    private readonly ConcurrentQueue<UnexpectedError> _entries = new();

    public IReadOnlyCollection<UnexpectedError> Entries => _entries;

    public void Record(UnexpectedError unexpectedError) => _entries.Enqueue(unexpectedError);
}

/// <summary>Fake time that signals each timer created, so a test knows when the loop waits for its next attempt.</summary>
internal sealed class SignalingTimeProvider : TimeProvider, IDisposable
{
    private readonly FakeTimeProvider _inner = new();
    private readonly SemaphoreSlim _timers = new(0);

    public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow();

    public override long GetTimestamp() => _inner.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = _inner.CreateTimer(callback, state, dueTime, period);
        _timers.Release();
        return timer;
    }

    public void Advance(TimeSpan delta) => _inner.Advance(delta);

    public async Task WaitForTimerAsync() =>
        Assert.True(
            await _timers.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken),
            "Timed out waiting for the next attempt to be scheduled.");

    public void Dispose() => _timers.Dispose();
}

/// <summary>
/// TCP proxy in front of the test database. Down: accepts and closes every connection at once, like a database that
/// is restarting. Up: forwards to the database.
/// </summary>
internal sealed class DatabaseProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly string _targetHost;
    private readonly int _targetPort;
    private readonly Task _accepting;
    private volatile bool _isUp;

    public DatabaseProxy(string connectionString)
    {
        var target = new NpgsqlConnectionStringBuilder(connectionString);
        _targetHost = target.Host!;
        _targetPort = target.Port;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        ConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Host = "127.0.0.1",
            Port = Port,
            Pooling = false,
        }.ConnectionString;
        _accepting = AcceptAsync();
    }

    public int Port { get; }

    public string ConnectionString { get; }

    public bool IsUp
    {
        set => _isUp = value;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            if (!_isUp)
            {
                client.Dispose();
                continue;
            }

            _ = ForwardAsync(client);
        }
    }

    private async Task ForwardAsync(TcpClient client)
    {
        using (client)
        using (var server = new TcpClient())
        {
            try
            {
                await server.ConnectAsync(_targetHost, _targetPort, _stop.Token);
                var clientStream = client.GetStream();
                var serverStream = server.GetStream();
                await Task.WhenAny(
                    clientStream.CopyToAsync(serverStream, _stop.Token),
                    serverStream.CopyToAsync(clientStream, _stop.Token));
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // Connection closed by either side or the proxy stopped.
            }
        }
    }
}

internal static class Database
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Unpooled: a session advisory lock held by a test must end when the connection is disposed.</summary>
    public static async Task<NpgsqlConnection> HoldMigrationLockAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(connection, $"SELECT pg_advisory_lock({ModuleSchemaMigrator<AlphaDbContext>.LockKey})");
        return connection;
    }

    public static async Task WaitForLockWaitersAsync(string connectionString, int expected)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        const string sql = """
            SELECT count(*)::int FROM pg_locks
            WHERE locktype = 'advisory' AND NOT granted
              AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
            """;
        while (await ScalarAsync<int>(connectionString, sql) != expected)
        {
            Assert.True(TimeProvider.System.GetUtcNow() < deadline, "Timed out waiting for the migrators to wait for the lock.");
            await Task.Delay(50, Cancellation);
        }
    }

    /// <summary>Ends the sessions of the migrators that wait for the lock, like a database restart.</summary>
    public static Task TerminateLockWaitersAsync(string connectionString) =>
        ExecuteAsync(
            connectionString,
            """
            SELECT pg_terminate_backend(pid) FROM pg_locks
            WHERE locktype = 'advisory' AND NOT granted
              AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
            """);

    public static string WithCommandTimeout(string connectionString, int seconds) =>
        new NpgsqlConnectionStringBuilder(connectionString) { CommandTimeout = seconds }.ConnectionString;

    public static async Task<List<string>> HistoryAsync(string connectionString, string schema)
    {
        var ids = new List<string>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            $"SELECT \"MigrationId\" FROM \"{schema}\".\"__EFMigrationsHistory\" ORDER BY 1",
            connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        while (await reader.ReadAsync(Cancellation))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    public static async Task<bool> TableExistsAsync(string connectionString, string qualifiedName) =>
        await ScalarAsync<bool>(connectionString, $"SELECT to_regclass('{qualifiedName}') IS NOT NULL");

    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(connection, sql);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)Convert.ChangeType(await command.ExecuteScalarAsync(Cancellation), typeof(T), CultureInfo.InvariantCulture)!;
    }
}
