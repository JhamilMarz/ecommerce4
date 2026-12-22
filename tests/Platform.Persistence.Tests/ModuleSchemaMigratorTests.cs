using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Testing;
using Platform.Web;
using Platform.Web.ErrorLog;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Platform.Persistence.Tests;

public sealed class ModuleSchemaMigratorTests(PostgresFixture postgres)
{
    // ILogger<T> drops the generic arguments from the category.
    private const string MigratorCategory = "Platform.Persistence.ModuleSchemaMigrator";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Startup_CreatesSchemaAndAppliesMigrationsWithoutHoldingTheHost()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var errorLog = new RecordingErrorLog();
        IHost host;
        await using (await Database.HoldMigrationLockAsync(connectionString))
        {
            // The migrator is stuck on the lock, yet the host has started.
            host = await StartAsync(connectionString, errorLog);
            await Database.WaitForLockWaitersAsync(connectionString, expected: 1);
            Assert.False(Migrator<AlphaDbContext>(host).IsMigrated);
        }

        using (host)
        {
            await DoneAsync<AlphaDbContext>(host);

            Assert.True(Migrator<AlphaDbContext>(host).IsMigrated);
            Assert.Equal([AlphaDbContext.CreateItemsId, AlphaDbContext.AddLabelsId], await Database.HistoryAsync(connectionString, "alpha"));
            Assert.True(await Database.TableExistsAsync(connectionString, "alpha.items"));
            Assert.Empty(errorLog.Entries);
        }
    }

    [Fact]
    public async Task UpToDateSchema_RestartAppliesNothing()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        using (var first = await StartAsync(connectionString, new RecordingErrorLog()))
        {
            await DoneAsync<AlphaDbContext>(first);
        }

        using var second = await StartAsync(connectionString, new RecordingErrorLog());
        await DoneAsync<AlphaDbContext>(second);

        Assert.True(Migrator<AlphaDbContext>(second).IsMigrated);
        Assert.Equal(2, (await Database.HistoryAsync(connectionString, "alpha")).Count);
    }

    [Fact]
    public async Task TwoHostsOnOneEmptyDatabase_BothFinishWithoutErrors()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var errorLogs = new[] { new RecordingErrorLog(), new RecordingErrorLog() };
        using var logs = new CapturingLoggerProvider();
        IHost[] hosts;
        await using (await Database.HoldMigrationLockAsync(connectionString))
        {
            hosts = await Task.WhenAll(
                StartAsync(connectionString, errorLogs[0], logs: logs),
                StartAsync(connectionString, errorLogs[1], logs: logs));

            // Both race for the same empty database once the lock is free.
            await Database.WaitForLockWaitersAsync(connectionString, expected: 2);
        }

        try
        {
            await Task.WhenAll(hosts.Select(DoneAsync<AlphaDbContext>));

            Assert.All(hosts, host => Assert.True(Migrator<AlphaDbContext>(host).IsMigrated));
            Assert.All(errorLogs, errorLog => Assert.Empty(errorLog.Entries));
            Assert.Empty(logs.Entries);
            Assert.Equal([AlphaDbContext.CreateItemsId, AlphaDbContext.AddLabelsId], await Database.HistoryAsync(connectionString, "alpha"));
        }
        finally
        {
            Array.ForEach(hosts, host => host.Dispose());
        }
    }

    [Fact]
    public async Task DatabaseDown_WarnsWithoutConnectionDataAndSucceedsWhenItReturns()
    {
        await using var proxy = new DatabaseProxy(await postgres.CreateDatabaseAsync(Cancellation));
        var errorLog = new RecordingErrorLog();
        using var logs = new CapturingLoggerProvider();
        using var time = new SignalingTimeProvider();
        using var host = await StartAsync(proxy.ConnectionString, errorLog, logs, time);

        await time.WaitForTimerAsync();
        Assert.DoesNotContain(logs.Entries, entry => entry.Message.Contains("127.0.0.1", StringComparison.Ordinal));
        var warning = Assert.Single(MigratorLogs(logs));
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal(MigratorCategory, warning.Category);
        Assert.Contains("alpha", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(proxy.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("postgres", warning.Message, StringComparison.OrdinalIgnoreCase);

        // Still down: no attempt before the delay, a new one after it.
        time.Advance(ModuleSchemaMigrator<AlphaDbContext>.FirstDelay);
        await time.WaitForTimerAsync();
        Assert.Equal(2, MigratorLogs(logs).Count);
        Assert.False(Migrator<AlphaDbContext>(host).IsMigrated);

        proxy.IsUp = true;
        time.Advance(ModuleSchemaMigrator<AlphaDbContext>.FirstDelay * 2);
        await DoneAsync<AlphaDbContext>(host);

        Assert.True(Migrator<AlphaDbContext>(host).IsMigrated);
        Assert.Equal(2, MigratorLogs(logs).Count);
        Assert.Empty(errorLog.Entries);
    }

    [Fact]
    public async Task WrongPassword_IsLoggedAsErrorAndRecorded()
    {
        var target = new NpgsqlConnectionStringBuilder(await postgres.CreateDatabaseAsync(Cancellation));
        target.Password += "-wrong";
        var connectionString = target.ConnectionString;
        var errorLog = new RecordingErrorLog();
        using var logs = new CapturingLoggerProvider();
        using var time = new SignalingTimeProvider();
        using var host = await StartAsync(connectionString, errorLog, logs, time);

        await time.WaitForTimerAsync();

        Assert.Equal(LogLevel.Error, Assert.Single(MigratorLogs(logs)).Level);
        Assert.Equal("GENERAL.UNEXPECTED", Assert.Single(errorLog.Entries).Code);
        Assert.False(Migrator<AlphaDbContext>(host).IsMigrated);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task MissingConnectionString_WarnsOnceAndHostStarts(string? connectionString)
    {
        var errorLog = new RecordingErrorLog();
        using var logs = new CapturingLoggerProvider();
        using var host = await StartAsync(connectionString, errorLog, logs);

        await DoneAsync<AlphaDbContext>(host);

        var warning = Assert.Single(logs.Entries);
        Assert.Equal(MigratorCategory, warning.Category);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains(PersistenceExtensions.ConnectionStringName, warning.Message, StringComparison.Ordinal);
        Assert.False(Migrator<AlphaDbContext>(host).IsMigrated);
        Assert.Empty(errorLog.Entries);
    }

    [Fact]
    public async Task LockHeldLongerThanTheCommandTimeout_WaitsWithoutWarnings()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var errorLog = new RecordingErrorLog();
        using var logs = new CapturingLoggerProvider();
        IHost host;
        await using (await Database.HoldMigrationLockAsync(connectionString))
        {
            host = await StartAsync(Database.WithCommandTimeout(connectionString, seconds: 1), errorLog, logs);
            await Database.WaitForLockWaitersAsync(connectionString, expected: 1);

            // Npgsql measures the command timeout in real time.
            await Task.Delay(TimeSpan.FromSeconds(2), Cancellation);
        }

        using (host)
        {
            await DoneAsync<AlphaDbContext>(host);

            Assert.True(Migrator<AlphaDbContext>(host).IsMigrated);
            Assert.Empty(logs.Entries);
            Assert.Empty(errorLog.Entries);
        }
    }

    [Fact]
    public async Task MigrationSlowerThanTheCommandTimeout_IsAppliedAtTheFirstAttempt()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await Database.ExecuteAsync(connectionString, $"CREATE SCHEMA alpha; CREATE TABLE alpha.{AlphaDbContext.SlowMarkerTable} ();");
        var errorLog = new RecordingErrorLog();
        using var logs = new CapturingLoggerProvider();
        using var host = await StartAsync(Database.WithCommandTimeout(connectionString, seconds: 1), errorLog, logs);

        await DoneAsync<AlphaDbContext>(host);

        Assert.True(Migrator<AlphaDbContext>(host).IsMigrated);
        Assert.Empty(logs.Entries);
        Assert.Empty(errorLog.Entries);
    }

    [Fact]
    public async Task ConnectionLostDuringTheAttempt_WarnsAndTriesAgain()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var errorLog = new RecordingErrorLog();
        using var logs = new CapturingLoggerProvider();
        using var time = new SignalingTimeProvider();
        IHost host;
        await using (await Database.HoldMigrationLockAsync(connectionString))
        {
            host = await StartAsync(connectionString, errorLog, logs, time);
            await Database.WaitForLockWaitersAsync(connectionString, expected: 1);
            await Database.TerminateLockWaitersAsync(connectionString);
            await time.WaitForTimerAsync();
        }

        using (host)
        {
            Assert.Equal(LogLevel.Warning, Assert.Single(MigratorLogs(logs)).Level);

            time.Advance(ModuleSchemaMigrator<AlphaDbContext>.FirstDelay);
            await DoneAsync<AlphaDbContext>(host);

            Assert.True(Migrator<AlphaDbContext>(host).IsMigrated);
            Assert.Empty(errorLog.Entries);
        }
    }

    [Theory]
    [InlineData("P0001")]
    [InlineData("55P03")] // lock_not_available: transient for Npgsql, but the database is there.
    public async Task FailingMigration_IsLoggedRecordedAndTriedAgain(string sqlState)
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await Database.ExecuteAsync(
            connectionString,
            $"""
            CREATE SCHEMA alpha;
            CREATE TABLE alpha.{AlphaDbContext.FailMarkerTable} ();
            COMMENT ON TABLE alpha.{AlphaDbContext.FailMarkerTable} IS '{sqlState}';
            """);
        var errorLog = new RecordingErrorLog();
        using var logs = new CapturingLoggerProvider();
        using var time = new SignalingTimeProvider();
        using var host = await StartAsync(connectionString, errorLog, logs, time);

        await time.WaitForTimerAsync();
        var logged = Assert.Single(MigratorLogs(logs));
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Equal(MigratorCategory, logged.Category);
        var entry = Assert.Single(errorLog.Entries);
        Assert.Equal("GENERAL.UNEXPECTED", entry.Code);
        Assert.Equal([AlphaDbContext.CreateItemsId], await Database.HistoryAsync(connectionString, "alpha"));

        await Database.ExecuteAsync(connectionString, $"DROP TABLE alpha.{AlphaDbContext.FailMarkerTable};");
        time.Advance(ModuleSchemaMigrator<AlphaDbContext>.FirstDelay);
        await DoneAsync<AlphaDbContext>(host);

        Assert.True(Migrator<AlphaDbContext>(host).IsMigrated);
        Assert.Equal([AlphaDbContext.CreateItemsId, AlphaDbContext.AddLabelsId], await Database.HistoryAsync(connectionString, "alpha"));
        Assert.Single(errorLog.Entries);
    }

    [Fact]
    public async Task Shutdown_WhileWaitingForTheDatabase_EndsWithoutErrors()
    {
        await using var proxy = new DatabaseProxy(await postgres.CreateDatabaseAsync(Cancellation));
        var errorLog = new RecordingErrorLog();
        using var time = new SignalingTimeProvider();
        using var host = await StartAsync(proxy.ConnectionString, errorLog, time: time);
        await time.WaitForTimerAsync();

        await host.StopAsync(Cancellation);

        var task = Migrator<AlphaDbContext>(host).ExecuteTask!;
        Assert.Equal(TaskStatus.RanToCompletion, task.Status);
        Assert.Empty(errorLog.Entries);
    }

    [Fact]
    public async Task TwoModulesInOneDatabase_KeepSeparateSchemasAndHistoryTables()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        using var host = await StartAsync(connectionString, new RecordingErrorLog(), withBeta: true);

        await DoneAsync<AlphaDbContext>(host);
        await DoneAsync<BetaDbContext>(host);

        Assert.Equal([AlphaDbContext.CreateItemsId, AlphaDbContext.AddLabelsId], await Database.HistoryAsync(connectionString, "alpha"));
        Assert.Equal([BetaDbContext.CreateEntriesId], await Database.HistoryAsync(connectionString, "beta"));
        Assert.False(await Database.TableExistsAsync(connectionString, "public.\"__EFMigrationsHistory\""));
        Assert.True(await Database.TableExistsAsync(connectionString, "alpha.items"));
        Assert.True(await Database.TableExistsAsync(connectionString, "beta.entries"));
        Assert.False(await Database.TableExistsAsync(connectionString, "beta.items"));
    }

    [Fact]
    public async Task Ready_Answers503UntilEveryModuleSchemaIsMigratedWithoutWaiting()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:" + PersistenceExtensions.ConnectionStringName] = connectionString;
        builder.Services.AddPlatformWeb();
        builder.Services.AddModuleDbContext<AlphaDbContext>(builder.Configuration, AlphaDbContext.Schema);
        builder.Services.AddModuleDbContext<BetaDbContext>(builder.Configuration, BetaDbContext.Schema);
        await using var app = builder.Build();
        app.UsePlatformWeb();

        HttpClient client;
        await using (await Database.HoldMigrationLockAsync(connectionString))
        {
            await app.StartAsync(Cancellation);
            client = app.GetTestClient();
            await Database.WaitForLockWaitersAsync(connectionString, expected: 2);

            // The migrators wait on the database; the check does not.
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await ReadyAsync(client));
        }

        await DoneAsync<AlphaDbContext>(app);
        await DoneAsync<BetaDbContext>(app);
        Assert.Equal(HttpStatusCode.OK, await ReadyAsync(client));
        client.Dispose();
    }

    private static async Task<HttpStatusCode> ReadyAsync(HttpClient client)
    {
        using var response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Cancellation)
            .WaitAsync(ModuleSchemasHealthCheck.Timeout, Cancellation);
        return response.StatusCode;
    }

    private static async Task<IHost> StartAsync(
        string? connectionString,
        RecordingErrorLog errorLog,
        CapturingLoggerProvider? logs = null,
        TimeProvider? time = null,
        bool withBeta = false)
    {
        var builder = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:" + PersistenceExtensions.ConnectionStringName] = connectionString }))
            .ConfigureServices((context, services) =>
            {
                services.AddLogging(logging =>
                {
                    if (logs is not null)
                    {
                        logging.AddProvider(logs);
                    }
                });
                services.AddSingleton<IErrorLog>(errorLog);
                if (time is not null)
                {
                    services.AddSingleton(time);
                }

                services.AddModuleDbContext<AlphaDbContext>(context.Configuration, AlphaDbContext.Schema);
                if (withBeta)
                {
                    services.AddModuleDbContext<BetaDbContext>(context.Configuration, BetaDbContext.Schema);
                }
            });
        return await builder.StartAsync(Cancellation);
    }

    private static List<LogEntry> MigratorLogs(CapturingLoggerProvider logs) =>
        [.. logs.Entries.Where(entry => entry.Category == MigratorCategory)];

    private static ModuleSchemaMigrator<TContext> Migrator<TContext>(IHost host)
        where TContext : Microsoft.EntityFrameworkCore.DbContext =>
        host.Services.GetRequiredService<ModuleSchemaMigrator<TContext>>();

    private static Task DoneAsync<TContext>(IHost host)
        where TContext : Microsoft.EntityFrameworkCore.DbContext =>
        Migrator<TContext>(host).ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
}
