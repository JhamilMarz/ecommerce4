using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Testing;
using Platform.Web.ErrorLog;

namespace Platform.MultiTenancy.Tests;

public sealed class TenantSchemaProvisioningTests(PostgresFixture postgres)
{
    private const string TenantHeader = "X-Test-Tenant";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FirstRequest_CreatesAndMigratesSchemaBeforeEndpoint()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var host = await StartAsync(connectionString);

        var response = await host.GetAsync("acme");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("2", await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal(
            "__EFMigrationsHistory,applied_migrations,notes,tags",
            await ScalarAsync(connectionString, "SELECT string_agg(table_name, ',' ORDER BY table_name) FROM information_schema.tables WHERE table_schema = 't_acme'"));
    }

    [Fact]
    public async Task LaterRequests_DoNotTouchProvisioning()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var host = await StartAsync(connectionString);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("acme")).StatusCode);
        }

        Assert.Equal(1, host.Migrator.Calls);
    }

    [Fact]
    public async Task ConcurrentFirstRequests_RunMigratorOnce()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var host = await StartAsync(connectionString, delay: TimeSpan.FromMilliseconds(300));

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => host.GetAsync("acme"), Cancellation)));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(1, host.Migrator.Calls);
    }

    [Fact]
    public async Task FailedProvisioning_Gives500LogsErrorAndNextRequestRetries()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var host = await StartAsync(connectionString, failFirst: true);

        var failed = await host.GetAsync("acme");

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Contains("GENERAL.UNEXPECTED", await failed.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        var entry = Assert.Single(host.ErrorLog.Entries);
        Assert.Equal("GENERAL.UNEXPECTED", entry.Code);
        Assert.NotEqual(Guid.Empty, entry.TenantId);
        Assert.Equal("", await ScalarAsync(connectionString, "SELECT coalesce(to_regnamespace('t_acme')::text, '')"));

        var retried = await host.GetAsync("acme");

        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal(2, host.Migrator.Calls);
        Assert.Single(host.ErrorLog.Entries);
    }

    [Fact]
    public async Task RequestWithoutTenant_DoesNotTouchProvisioning()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var host = await StartAsync(connectionString);

        var response = await host.GetAsync(null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, host.Migrator.Calls);
        Assert.Empty(host.ErrorLog.Entries);
    }

    [Fact]
    public async Task CancelledWaiter_DoesNotBreakTheOtherWaiters()
    {
        var migrator = new GatedMigrator();
        var provisioner = new TenantSchemaProvisioner<NotesDbContext>(
            migrator,
            new ApplicationLifetime(NullLogger<ApplicationLifetime>.Instance));
        var tenant = new TenantInfo(TenantIdFor("acme"), "acme");
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var first = provisioner.EnsureAsync(tenant, cancelled.Token);
        var second = provisioner.EnsureAsync(tenant, Cancellation);
        await migrator.Entered.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // The shared run goes on, unaware of the cancelled request.
        Assert.False(second.IsCompleted);
        migrator.Release();
        await second.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        await provisioner.EnsureAsync(tenant, Cancellation);

        Assert.Equal(1, migrator.Calls);
        Assert.False(migrator.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task HostStopping_CancelsTheSharedRunAndALaterCallStartsANewOne()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var host = await StartAsync(connectionString);
        var tenant = new TenantInfo(TenantIdFor("acme"), "acme");

        // Plays a stuck lock holder: the run of the real migrator waits for the schema lock without time limit.
        await using var holder = new NpgsqlConnection(connectionString);
        await holder.OpenAsync(Cancellation);
        await using var lockCommand = new NpgsqlCommand(
            $"SELECT pg_advisory_lock({TenantSchemaMigrator.SchemaLockNamespace}, hashtext('{tenant.Schema}'))",
            holder);
        await lockCommand.ExecuteNonQueryAsync(Cancellation);

        var first = host.Provisioner.EnsureAsync(tenant, Cancellation);
        var second = host.Provisioner.EnsureAsync(tenant, Cancellation);
        await WaitForLockWaiterAsync(connectionString);

        host.StopApplication();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(30), Cancellation));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(30), Cancellation));
        Assert.True(first.IsCompleted);
        Assert.Equal(1, host.Migrator.Calls);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => host.Provisioner.EnsureAsync(tenant, Cancellation).WaitAsync(TimeSpan.FromSeconds(30), Cancellation));
        Assert.Equal(2, host.Migrator.Calls);
    }

    private static async Task WaitForLockWaiterAsync(string connectionString)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (await ScalarAsync(
            connectionString,
            "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())") != "1")
        {
            Assert.True(TimeProvider.System.GetUtcNow() < deadline, "Timed out waiting for the run to wait for the lock.");
            await Task.Delay(50, Cancellation);
        }
    }

    private static async Task<TestApp> StartAsync(string connectionString, TimeSpan? delay = null, bool failFirst = false)
    {
        var errorLog = new RecordingErrorLog();
        var migrator = new CountingMigrator(delay ?? TimeSpan.Zero, failFirst);
        var host = await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.None));
                    services.AddTenantDbContext<NotesDbContext>(connectionString);
                    services.AddTenantSchema<NotesDbContext>();
                    services.AddSingleton<IErrorLog>(errorLog);
                    services.AddSingleton(provider =>
                    {
                        migrator.Inner = new TenantSchemaMigrator(
                            provider.GetRequiredService<IServiceScopeFactory>(),
                            TimeProvider.System,
                            provider.GetRequiredService<ILogger<TenantSchemaMigrator>>());
                        return migrator;
                    });
                    services.AddSingleton<ITenantSchemaMigrator>(provider => provider.GetRequiredService<CountingMigrator>());
                })
                .Configure(app =>
                {
                    // Stands in for authentication: the tenant comes from a header.
                    app.Use(async (context, next) =>
                    {
                        if (context.Request.Headers.TryGetValue(TenantHeader, out var key))
                        {
                            context.RequestServices.GetRequiredService<ITenantContext>()
                                .SetTenant(new TenantInfo(TenantIdFor(key.ToString()), key.ToString()));
                        }

                        await next();
                    });
                    app.UseTenantSchema<NotesDbContext>();
                    app.Run(async context =>
                    {
                        var tenant = context.RequestServices.GetRequiredService<ITenantContext>().Tenant;
                        if (tenant is null)
                        {
                            await context.Response.WriteAsync("none", Cancellation);
                            return;
                        }

                        var db = context.RequestServices.GetRequiredService<NotesDbContext>();
                        var count = await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM applied_migrations").SingleAsync(Cancellation);
                        await context.Response.WriteAsync(count.ToString(CultureInfo.InvariantCulture), Cancellation);
                    });
                }))
            .StartAsync(Cancellation);
        return new TestApp(host, host.GetTestClient(), migrator, errorLog);
    }

    private static Guid TenantIdFor(string key) => new(key.PadRight(16, '_')[..16].Select(c => (byte)c).ToArray());

    private static async Task<string> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync(Cancellation), CultureInfo.InvariantCulture)!;
    }

    private sealed class TestApp(IHost host, HttpClient client, CountingMigrator migrator, RecordingErrorLog errorLog) : IAsyncDisposable
    {
        public CountingMigrator Migrator { get; } = migrator;

        public RecordingErrorLog ErrorLog { get; } = errorLog;

        public TenantSchemaProvisioner<NotesDbContext> Provisioner =>
            host.Services.GetRequiredService<TenantSchemaProvisioner<NotesDbContext>>();

        public void StopApplication() => host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();

        public Task<HttpResponseMessage> GetAsync(string? tenantKey)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/");
            if (tenantKey is not null)
            {
                request.Headers.Add(TenantHeader, tenantKey);
            }

            return client.SendAsync(request, Cancellation);
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await host.StopAsync(CancellationToken.None);
            host.Dispose();
        }
    }

    private sealed class GatedMigrator : ITenantSchemaMigrator
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public CancellationToken Token { get; private set; }

        public Task Entered => _entered.Task;

        public void Release() => _gate.TrySetResult();

        public async Task<bool> MigrateAsync<TContext>(TenantInfo tenant, CancellationToken cancellationToken = default)
            where TContext : DbContext
        {
            Interlocked.Increment(ref _calls);
            Token = cancellationToken;
            _entered.TrySetResult();
            await _gate.Task.ConfigureAwait(false);
            return true;
        }
    }

    private sealed class CountingMigrator(TimeSpan delay, bool failFirst) : ITenantSchemaMigrator
    {
        private int _calls;

        public TenantSchemaMigrator? Inner { get; set; }

        public int Calls => Volatile.Read(ref _calls);

        public async Task<bool> MigrateAsync<TContext>(TenantInfo tenant, CancellationToken cancellationToken = default)
            where TContext : DbContext
        {
            var call = Interlocked.Increment(ref _calls);
            await Task.Delay(delay, cancellationToken);
            if (failFirst && call == 1)
            {
                throw new InvalidOperationException("forced provisioning failure");
            }

            return await Inner!.MigrateAsync<TContext>(tenant, cancellationToken);
        }
    }

    private sealed class RecordingErrorLog : IErrorLog
    {
        private readonly ConcurrentQueue<UnexpectedError> _entries = new();

        public IReadOnlyCollection<(string Code, Guid? TenantId)> Entries =>
            [.. _entries.Select(entry => (entry.Code, entry.TenantId))];

        public void Record(UnexpectedError unexpectedError) => _entries.Enqueue(unexpectedError);
    }
}
