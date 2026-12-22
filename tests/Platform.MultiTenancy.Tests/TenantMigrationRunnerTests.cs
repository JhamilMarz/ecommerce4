using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Testing;
using Platform.Web.ErrorLog;

namespace Platform.MultiTenancy.Tests;

public sealed class TenantMigrationRunnerTests(PostgresFixture postgres)
{
    private const string OldVersion = "00000000000000_old";

    private static readonly string[] _keys = ["acme", "beta", "gamma"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Startup_UpgradesEveryTenantAndMarksThemReady()
    {
        var connectionString = await SeedOldTenantsAsync();
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null);
        using var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null);

        await RunnerDoneAsync(host);

        Assert.Equal(0, await CountAsync(connectionString, $"last_migration = '{OldVersion}'"));
        Assert.Empty(errorLog.Entries);

        // Ready: a later lazy request of a tenant does not call the migrator again.
        var provisioner = host.Services.GetRequiredService<TenantSchemaProvisioner<NotesDbContext>>();
        await provisioner.EnsureAsync(new TenantInfo(TenantIdFor("acme"), "acme"), Cancellation);
        Assert.Equal(3, migrator.Calls);
    }

    [Fact]
    public async Task FailingTenant_IsRecordedAndOthersAreStillUpgraded()
    {
        var connectionString = await SeedOldTenantsAsync();
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: "beta");
        using var logs = new CapturingLoggerProvider();
        using var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null, logs);

        await RunnerDoneAsync(host);

        Assert.Equal(3, migrator.Calls);
        Assert.Equal(1, await CountAsync(connectionString, $"last_migration = '{OldVersion}'"));
        Assert.Equal(1, await CountAsync(connectionString, $"last_migration = '{OldVersion}' AND tenant_key = 'beta'"));
        var entry = Assert.Single(errorLog.Entries);
        Assert.Equal(TenantIdFor("beta"), entry.TenantId!.Value);

        var logged = Assert.Single(logs.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains(nameof(TenantMigrationRunner<NotesDbContext>), logged.Category, StringComparison.Ordinal);
        Assert.Contains(TenantIdFor("beta").ToString(), logged.Message, StringComparison.Ordinal);
        Assert.Contains(
            logged.Scopes.OfType<IEnumerable<KeyValuePair<string, object>>>().SelectMany(scope => scope),
            pair => pair.Key == "TenantId" && Equals(pair.Value, TenantIdFor("beta")));
    }

    [Fact]
    public async Task LazyRequestWhileRunnerWorks_SharesTheRunWithoutConflict()
    {
        var connectionString = await SeedOldTenantsAsync();
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null, blockKey: "acme");
        using var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null);
        await migrator.Entered.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        var provisioner = host.Services.GetRequiredService<TenantSchemaProvisioner<NotesDbContext>>();

        // The runner is stuck on acme, yet the host is up and a tenant not migrated yet is provisioned lazily.
        await provisioner.EnsureAsync(new TenantInfo(TenantIdFor("gamma"), "gamma"), Cancellation)
            .WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        Assert.Equal(1, await CountAsync(connectionString, $"tenant_key = 'gamma' AND last_migration <> '{OldVersion}'"));

        // A request of the tenant the runner is migrating waits for the same run.
        var acme = provisioner.EnsureAsync(new TenantInfo(TenantIdFor("acme"), "acme"), Cancellation);
        Assert.False(acme.IsCompleted);

        migrator.Release();
        await acme.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        await RunnerDoneAsync(host);

        Assert.Equal(0, await CountAsync(connectionString, $"last_migration = '{OldVersion}'"));
        Assert.Equal(1, migrator.CallsOf("acme"));
        Assert.Equal(1, migrator.CallsOf("beta"));
        Assert.Equal(1, migrator.CallsOf("gamma"));
        Assert.Equal(3, migrator.Calls);
        Assert.Empty(errorLog.Entries);
    }

    [Fact]
    public async Task Shutdown_StopsBetweenTenantsWithoutErrors()
    {
        var connectionString = await SeedOldTenantsAsync();
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null, blockKey: "acme");
        using var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null);
        await migrator.Entered.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        await host.StopAsync(Cancellation).WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        // Let the tenant in flight finish: the runner must not go on with the next ones.
        migrator.Release();
        await WaitForCountAsync(connectionString, $"last_migration = '{OldVersion}'", expected: 2);

        // StopAsync waited for the runner: it already ended, so no further tenant can start.
        await RunnerDoneAsync(host);
        Assert.Equal(1, migrator.Calls);
        Assert.Equal(2, await CountAsync(connectionString, $"last_migration = '{OldVersion}'"));
        Assert.Empty(errorLog.Entries);
    }

    [Fact]
    public async Task OptionFalse_RunsNothing()
    {
        var connectionString = await SeedOldTenantsAsync();
        var migrator = new WrappingMigrator(failingKey: null);
        using var host = await StartAsync(connectionString, migrator, new RecordingErrorLog(), migrateOnStartup: "false");

        // The runner returns at once when disabled: its end is the signal that nothing will run.
        await RunnerDoneAsync(host);

        Assert.Equal(0, migrator.Calls);
        Assert.Equal(3, await CountAsync(connectionString, $"last_migration = '{OldVersion}'"));
    }

    [Fact]
    public async Task ListingTenantsFails_HostKeepsRunningAndFailureIsRecorded()
    {
        var seeded = await postgres.CreateDatabaseAsync(Cancellation);
        var connectionString = new NpgsqlConnectionStringBuilder(seeded) { Database = "missing_database_c014" }.ConnectionString;
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null);
        using var logs = new CapturingLoggerProvider();
        using var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null, logs);

        await RunnerDoneAsync(host);

        var runner = host.Services.GetServices<IHostedService>().OfType<TenantMigrationRunner<NotesDbContext>>().Single();
        Assert.Equal(TaskStatus.RanToCompletion, runner.ExecuteTask!.Status);
        var entry = Assert.Single(errorLog.Entries);
        Assert.Equal("GENERAL.UNEXPECTED", entry.Code);
        Assert.Null(entry.TenantId);
        Assert.Equal(0, migrator.Calls);
        var logged = Assert.Single(logs.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains(nameof(TenantMigrationRunner<NotesDbContext>), logged.Category, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyDatabase_StartsAndStopsWithoutErrors()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null);
        var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null);

        await host.StopAsync(Cancellation);
        host.Dispose();

        Assert.Equal(0, migrator.Calls);
        Assert.Empty(errorLog.Entries);
    }

    [Fact]
    public async Task Directory_RecordedTenantsFirstThenTheOthersOnce()
    {
        var connectionString = await SeedOldTenantsAsync();
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null);
        var directory = new FakeDirectory(Tenant("delta"), Tenant("acme"), Tenant("delta"));
        using var logs = new CapturingLoggerProvider();
        using var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null, logs, directory);

        await RunnerDoneAsync(host);

        Assert.Equal(["acme", "beta", "gamma", "delta"], migrator.Keys);
        Assert.Equal(1, await CountAsync(connectionString, $"tenant_key = 'delta' AND tenant_id = '{TenantIdFor("delta")}'"));
        await ExecuteAsync(connectionString, "SELECT * FROM t_delta.\"__EFMigrationsHistory\"");
        Assert.Empty(errorLog.Entries);
        // Only the runner: EF Core logs its own error when it probes the history table of a new schema.
        Assert.DoesNotContain(
            logs.Entries,
            e => e.Category.Contains(nameof(TenantMigrationRunner<NotesDbContext>), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectoryFails_IsRecordedAndRecordedTenantsAreUpgraded(bool timeout)
    {
        var connectionString = await SeedOldTenantsAsync();
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null);
        Exception failure = timeout ? new TaskCanceledException("forced timeout") : new InvalidOperationException("forced");
        using var logs = new CapturingLoggerProvider();
        using var host = await StartAsync(
            connectionString, migrator, errorLog, migrateOnStartup: null, logs, new FakeDirectory(failure));

        await RunnerDoneAsync(host);

        Assert.Equal(0, await CountAsync(connectionString, $"last_migration = '{OldVersion}'"));
        var entry = Assert.Single(errorLog.Entries);
        Assert.Equal("GENERAL.UNEXPECTED", entry.Code);
        Assert.Null(entry.TenantId);
        var logged = Assert.Single(logs.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains(nameof(TenantMigrationRunner<NotesDbContext>), logged.Category, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DirectoryConflicts_AreSkippedWithAWarningOfIds()
    {
        var connectionString = await SeedOldTenantsAsync();
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null);
        var directory = new FakeDirectory(
            new TenantInfo(TenantIdFor("acme"), "other_key"),
            new TenantInfo(TenantIdFor("delta"), "beta"));
        using var logs = new CapturingLoggerProvider();
        using var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null, logs, directory);

        await RunnerDoneAsync(host);

        Assert.Equal(["acme", "beta", "gamma"], migrator.Keys);
        Assert.Empty(errorLog.Entries);
        var warnings = logs.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message).ToList();
        Assert.Equal(2, warnings.Count);
        Assert.Contains(TenantIdFor("acme").ToString(), warnings[0], StringComparison.Ordinal);
        Assert.Contains(TenantIdFor("delta").ToString(), warnings[1], StringComparison.Ordinal);
        Assert.Contains(TenantIdFor("beta").ToString(), warnings[1], StringComparison.Ordinal);
        Assert.DoesNotContain(warnings, message => message.Contains("other_key", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ShutdownWhileDirectoryAnswers_StopsWithoutErrors()
    {
        var connectionString = await SeedOldTenantsAsync();
        var errorLog = new RecordingErrorLog();
        var migrator = new WrappingMigrator(failingKey: null);
        var directory = new FakeDirectory();
        directory.Hang();
        using var logs = new CapturingLoggerProvider();
        using var host = await StartAsync(connectionString, migrator, errorLog, migrateOnStartup: null, logs, directory);
        await directory.Entered.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        await host.StopAsync(Cancellation).WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        await RunnerDoneAsync(host);

        Assert.Equal(3, migrator.Calls);
        Assert.Empty(errorLog.Entries);
        Assert.Empty(logs.Entries);
    }

    private static TenantInfo Tenant(string key) => new(TenantIdFor(key), key);

    private async Task<string> SeedOldTenantsAsync()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTenantDbContext<NotesDbContext>(connectionString);
        await using var provider = services.BuildServiceProvider();
        var migrator = provider.GetRequiredService<ITenantSchemaMigrator>();
        foreach (var key in _keys)
        {
            await migrator.MigrateAsync<NotesDbContext>(new TenantInfo(TenantIdFor(key), key), Cancellation);
        }

        await ExecuteAsync(connectionString, $"UPDATE public.tenant_schema_versions SET last_migration = '{OldVersion}'");
        return connectionString;
    }

    private static async Task<IHost> StartAsync(
        string connectionString,
        WrappingMigrator migrator,
        RecordingErrorLog errorLog,
        string? migrateOnStartup,
        CapturingLoggerProvider? logs = null,
        ITenantDirectory? directory = null)
    {
        var builder = new HostBuilder()
            .ConfigureAppConfiguration(configuration =>
            {
                if (migrateOnStartup is not null)
                {
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Platform:MultiTenancy:MigrateOnStartup"] = migrateOnStartup,
                    });
                }
            })
            .ConfigureServices(services =>
            {
                services.AddLogging(logging =>
                {
                    if (logs is null)
                    {
                        logging.SetMinimumLevel(LogLevel.None);
                        return;
                    }

                    logging.SetMinimumLevel(LogLevel.Warning);
                    logging.AddProvider(logs);
                });
                if (directory is not null)
                {
                    services.AddSingleton(directory);
                }

                services.AddTenantDbContext<NotesDbContext>(connectionString);
                services.AddSingleton<IErrorLog>(errorLog);
                services.AddSingleton<ITenantSchemaMigrator>(provider =>
                {
                    migrator.Inner = new TenantSchemaMigrator(
                        provider.GetRequiredService<IServiceScopeFactory>(),
                        TimeProvider.System,
                        provider.GetRequiredService<ILogger<TenantSchemaMigrator>>());
                    return migrator;
                });
                services.AddTenantSchema<NotesDbContext>();
            });
        return await builder.StartAsync(Cancellation);
    }

    /// <summary>Completes when the single pass of the startup runner ends (also when it is disabled or fails).</summary>
    private static Task RunnerDoneAsync(IHost host) =>
        host.Services.GetServices<IHostedService>()
            .OfType<TenantMigrationRunner<NotesDbContext>>()
            .Single()
            .ExecuteTask!
            .WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

    private static async Task WaitForCountAsync(string connectionString, string where, int expected)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (await CountAsync(connectionString, where) != expected)
        {
            Assert.True(TimeProvider.System.GetUtcNow() < deadline, "Timed out waiting for the tenant versions.");
            await Task.Delay(50, Cancellation);
        }
    }

    private static Guid TenantIdFor(string key) => new(key.PadRight(16, '_')[..16].Select(c => (byte)c).ToArray());

    private static async Task<int> CountAsync(string connectionString, string where)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand("SELECT count(*)::int FROM public.tenant_schema_versions WHERE " + where, connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(Cancellation), CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private sealed class WrappingMigrator(string? failingKey, string? blockKey = null) : ITenantSchemaMigrator
    {
        private readonly ConcurrentDictionary<string, int> _callsByKey = new(StringComparer.Ordinal);
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public TenantSchemaMigrator? Inner { get; set; }

        public int Calls => Volatile.Read(ref _calls);

        /// <summary>Completes when the tenant of <c>blockKey</c> reaches the migrator.</summary>
        public Task Entered => _entered.Task;

        public int CallsOf(string key) => _callsByKey.GetValueOrDefault(key);

        /// <summary>Tenant keys in the order of the calls.</summary>
        public ConcurrentQueue<string> Keys { get; } = new();

        public void Release() => _gate.TrySetResult();

        public async Task<bool> MigrateAsync<TContext>(TenantInfo tenant, CancellationToken cancellationToken = default)
            where TContext : DbContext
        {
            Interlocked.Increment(ref _calls);
            _callsByKey.AddOrUpdate(tenant.Key, 1, (_, count) => count + 1);
            Keys.Enqueue(tenant.Key);
            if (tenant.Key == failingKey)
            {
                throw new InvalidOperationException("forced tenant failure");
            }

            if (tenant.Key == blockKey)
            {
                _entered.TrySetResult();
                await _gate.Task.ConfigureAwait(false);
            }

            return await Inner!.MigrateAsync<TContext>(tenant, cancellationToken);
        }
    }

    private sealed class FakeDirectory : ITenantDirectory
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<IReadOnlyList<TenantInfo>> _answer = new();

        public FakeDirectory(params TenantInfo[] tenants)
        {
            Tenants = tenants;
            _answer.SetResult(tenants);
        }

        public FakeDirectory(Exception failure)
        {
            Tenants = [];
            _answer.SetException(failure);
        }

        private IReadOnlyList<TenantInfo> Tenants { get; }

        private bool Hangs { get; set; }

        public Task Entered => _entered.Task;

        /// <summary>The answer never comes and the token is ignored.</summary>
        public void Hang() => Hangs = true;

        public Task<IReadOnlyList<TenantInfo>> ListAsync(CancellationToken cancellationToken)
        {
            _entered.TrySetResult();
            return Hangs ? new TaskCompletionSource<IReadOnlyList<TenantInfo>>().Task : _answer.Task;
        }
    }

    private sealed record LogEntry(LogLevel Level, string Category, string Message, IReadOnlyList<object?> Scopes);

    private sealed class CapturingLoggerProvider : ILoggerProvider, ISupportExternalScope
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();
        private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

        public IReadOnlyCollection<LogEntry> Entries => _entries;

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, this);

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => owner._scopes.Push(state);

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var scopes = new List<object?>();
                owner._scopes.ForEachScope((scope, list) => list.Add(scope), scopes);
                owner._entries.Enqueue(new LogEntry(logLevel, category, formatter(state, exception), scopes));
            }
        }
    }

    private sealed class RecordingErrorLog : IErrorLog
    {
        private readonly ConcurrentQueue<UnexpectedError> _entries = new();

        public ConcurrentQueue<UnexpectedError> Entries => _entries;

        public void Record(UnexpectedError unexpectedError) => _entries.Enqueue(unexpectedError);
    }
}
