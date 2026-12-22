using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Testing;

namespace Platform.MultiTenancy.Tests;

public sealed class TenantSchemaMigratorTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset _now = new(2026, 12, 21, 10, 30, 0, TimeSpan.Zero);
    private static readonly TenantInfo _tenant = new(Guid.NewGuid(), "acme");
    private static readonly TenantInfo _otherTenant = new(Guid.NewGuid(), "globex");

    // pg_locks is cluster-wide: count only the locks of the database of the test.
    private const string AdvisoryLocksSql = """
        SELECT count(*) FROM pg_locks
        WHERE locktype = 'advisory' AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
        """;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MigrateAsync_NewTenant_CreatesSchemaTablesAndVersionRow()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var services = BuildServices(connectionString);

        var migrated = await Migrator(services).MigrateAsync<NotesDbContext>(_tenant, Cancellation);

        Assert.True(migrated);
        Assert.Equal(
            "__EFMigrationsHistory,applied_migrations,notes,tags",
            await ScalarAsync(connectionString, "SELECT string_agg(table_name, ',' ORDER BY table_name) FROM information_schema.tables WHERE table_schema = 't_acme'"));
        Assert.Equal(
            "tenant_schema_versions",
            await ScalarAsync(connectionString, "SELECT string_agg(table_name, ',') FROM information_schema.tables WHERE table_schema = 'public'"));
        Assert.Equal(
            $"{_tenant.Id}|acme|NotesDbContext|{NotesDbContext.AddTagsId}|2026-12-21T10:30:00Z",
            await VersionRowAsync(connectionString, "t_acme"));
    }

    [Fact]
    public async Task MigrateAsync_UpToDate_RunsNoDdlAndNoEfMigrations()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var log = new RecordingLoggerProvider();
        await using var services = BuildServices(connectionString, log);
        var migrator = Migrator(services);
        Assert.True(await migrator.MigrateAsync<NotesDbContext>(_tenant, Cancellation));
        Assert.Contains(log.Categories, IsEfMigrations);
        await ExecuteAsync(connectionString, """
            CREATE TABLE public.ddl_log (tag text NOT NULL);
            CREATE FUNCTION public.log_ddl() RETURNS event_trigger LANGUAGE plpgsql AS $$
            BEGIN
                INSERT INTO public.ddl_log (tag) VALUES (tg_tag);
            END $$;
            CREATE EVENT TRIGGER log_ddl ON ddl_command_start EXECUTE FUNCTION public.log_ddl();
            """);
        log.Clear();

        var migrated = await migrator.MigrateAsync<NotesDbContext>(_tenant, Cancellation);

        Assert.False(migrated);
        Assert.Equal("0", await ScalarAsync(connectionString, "SELECT count(*) FROM public.ddl_log"));
        Assert.DoesNotContain(log.Categories, IsEfMigrations);
        Assert.Equal("0", await ScalarAsync(connectionString, AdvisoryLocksSql));
    }

    [Fact]
    public async Task MigrateAsync_ParallelRuns_FinishAndApplyEachMigrationOnce()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var services = BuildServices(connectionString);
        var migrator = Migrator(services);

        // Two tenants also race to create the version table.
        var runs = Enumerable.Range(0, 12)
            .Select(i => Task.Run(
                () => migrator.MigrateAsync<NotesDbContext>(i % 2 == 0 ? _tenant : _otherTenant, Cancellation),
                Cancellation));
        var results = await Task.WhenAll(runs);

        Assert.Equal(2, results.Count(migrated => migrated));
        foreach (var schema in new[] { "t_acme", "t_globex" })
        {
            Assert.Equal(
                "AddTags:1,CreateNotes:1",
                await ScalarAsync(connectionString, $"SELECT string_agg(id || ':' || n, ',' ORDER BY id) FROM (SELECT id, count(*) AS n FROM {schema}.applied_migrations GROUP BY id) runs"));
            Assert.Equal("2", await ScalarAsync(connectionString, $"SELECT count(*) FROM {schema}.\"__EFMigrationsHistory\""));
        }

        Assert.Equal("2", await ScalarAsync(connectionString, "SELECT count(*) FROM public.tenant_schema_versions"));
        Assert.Equal("0", await ScalarAsync(connectionString, AdvisoryLocksSql));
    }

    [Fact]
    public async Task MigrateAsync_TenantAtFirstMigration_AppliesOnlySecond()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var services = BuildServices(connectionString);
        await MigrateToFirstAsync(services, connectionString);

        var migrated = await Migrator(services).MigrateAsync<NotesDbContext>(_tenant, Cancellation);

        Assert.True(migrated);
        Assert.Equal("CreateNotes,AddTags", await ScalarAsync(connectionString, "SELECT string_agg(id, ',' ORDER BY ctid) FROM t_acme.applied_migrations"));
        Assert.Equal(
            $"{_tenant.Id}|acme|NotesDbContext|{NotesDbContext.AddTagsId}|2026-12-21T10:30:00Z",
            await VersionRowAsync(connectionString, "t_acme"));
    }

    [Fact]
    public async Task MigrateAsync_MigrationFails_PropagatesKeepsVersionAndLaterRunCompletes()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var services = BuildServices(connectionString);
        var migrator = Migrator(services);
        await MigrateToFirstAsync(services, connectionString);
        await ExecuteAsync(connectionString, $"CREATE TABLE t_acme.{NotesDbContext.FailMarkerTable} (id int)");

        var exception = await Assert.ThrowsAnyAsync<PostgresException>(
            () => migrator.MigrateAsync<NotesDbContext>(_tenant, Cancellation));

        Assert.Contains("forced migration failure", exception.MessageText, StringComparison.Ordinal);
        Assert.Equal(
            $"{_tenant.Id}|acme|NotesDbContext|{NotesDbContext.CreateNotesId}|2026-01-01T00:00:00Z",
            await VersionRowAsync(connectionString, "t_acme"));
        Assert.Equal("", await ScalarAsync(connectionString, "SELECT coalesce(to_regclass('t_acme.tags')::text, '')"));
        Assert.Equal("0", await ScalarAsync(connectionString, AdvisoryLocksSql));

        await ExecuteAsync(connectionString, $"DROP TABLE t_acme.{NotesDbContext.FailMarkerTable}");
        Assert.True(await migrator.MigrateAsync<NotesDbContext>(_tenant, Cancellation));

        Assert.Equal("CreateNotes,AddTags", await ScalarAsync(connectionString, "SELECT string_agg(id, ',' ORDER BY ctid) FROM t_acme.applied_migrations"));
        Assert.Equal(
            $"{_tenant.Id}|acme|NotesDbContext|{NotesDbContext.AddTagsId}|2026-12-21T10:30:00Z",
            await VersionRowAsync(connectionString, "t_acme"));
    }

    [Fact]
    public async Task MigrateAsync_MigrationFailsAndUnlockFails_CallerGetsMigrationException()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var log = new RecordingLoggerProvider();
        await using var services = BuildServices(connectionString, log);
        await MigrateToFirstAsync(services, connectionString);

        // The migration kills its own session: the migration fails and the connection is gone for the unlock.
        await ExecuteAsync(connectionString, """
            CREATE FUNCTION public.kill_session() RETURNS event_trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM pg_terminate_backend(pg_backend_pid());
                PERFORM pg_sleep(5);
            END $$;
            CREATE EVENT TRIGGER kill_session ON ddl_command_start WHEN TAG IN ('CREATE TABLE')
                EXECUTE FUNCTION public.kill_session();
            """);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => Migrator(services).MigrateAsync<NotesDbContext>(_tenant, Cancellation));

        Assert.Equal(PostgresErrorCodes.AdminShutdown, exception.SqlState);
        var warning = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("t_acme", warning.Message, StringComparison.Ordinal);
        Assert.Null(warning.Exception);
    }

    [Fact]
    public async Task MigrateAsync_MigrationSucceedsAndUnlockFails_Succeeds()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var log = new RecordingLoggerProvider();
        await using var services = BuildServices(connectionString, log);
        var role = "no_unlock_" + Guid.NewGuid().ToString("N");

        // After the version row is written, the session switches to a role that may not call pg_advisory_unlock.
        await ExecuteAsync(connectionString, $$"""
            CREATE ROLE {{role}};
            REVOKE EXECUTE ON FUNCTION pg_catalog.pg_advisory_unlock(integer, integer) FROM PUBLIC;
            CREATE FUNCTION public.switch_role() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM set_config('role', '{{role}}', false);
                RETURN NEW;
            END $$;
            CREATE TABLE public.tenant_schema_versions (
                schema_name text NOT NULL,
                db_context text NOT NULL,
                tenant_id uuid NOT NULL,
                tenant_key text NOT NULL,
                last_migration text NOT NULL,
                migrated_at timestamptz NOT NULL,
                CONSTRAINT pk_tenant_schema_versions PRIMARY KEY (schema_name, db_context)
            );
            CREATE TRIGGER switch_role AFTER INSERT ON public.tenant_schema_versions
                FOR EACH ROW EXECUTE FUNCTION public.switch_role();
            """);

        var migrated = await Migrator(services).MigrateAsync<NotesDbContext>(_tenant, Cancellation);

        Assert.True(migrated);
        var warning = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("t_acme", warning.Message, StringComparison.Ordinal);
        Assert.Contains("PostgresException", warning.Message, StringComparison.Ordinal);
        Assert.Null(warning.Exception);
    }

    [Fact]
    public async Task MigrateAsync_RecordedByNewerVersion_SkipsWithoutGoingBack()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var services = BuildServices(connectionString);
        await ExecuteAsync(connectionString, TenantSchemaMigrator.CreateVersionsTableSql);
        await InsertVersionAsync(connectionString, "29991231000000_FromNewerRelease");

        var migrated = await Migrator(services).MigrateAsync<NotesDbContext>(_tenant, Cancellation);

        Assert.False(migrated);
        Assert.Equal("", await ScalarAsync(connectionString, "SELECT coalesce(to_regnamespace('t_acme')::text, '')"));
        Assert.EndsWith("|29991231000000_FromNewerRelease|2026-01-01T00:00:00Z", await VersionRowAsync(connectionString, "t_acme"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MigrateAsync_ContextWithoutMigrations_Throws()
    {
        await using var services = BuildServices("Host=localhost");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Migrator(services).MigrateAsync<ItemsDbContext>(_tenant, Cancellation));
    }

    [Fact]
    public async Task MigrateAsync_NullTenant_Throws()
    {
        await using var services = BuildServices("Host=localhost");

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => Migrator(services).MigrateAsync<NotesDbContext>(null!, Cancellation));
    }

    private static ITenantSchemaMigrator Migrator(IServiceProvider services) =>
        services.GetRequiredService<ITenantSchemaMigrator>();

    private static bool IsEfMigrations(string category) =>
        category.StartsWith(DbLoggerCategory.Migrations.Name, StringComparison.Ordinal);

    private static ServiceProvider BuildServices(string connectionString, RecordingLoggerProvider? log = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Trace);
            if (log is not null)
            {
                logging.AddProvider(log);
            }
        });
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(_now));
        services.AddTenantDbContext<NotesDbContext>(connectionString);
        services.AddTenantDbContext<ItemsDbContext>(connectionString);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <summary>State left by an older release: schema at the first migration, version row recorded by it.</summary>
    private static async Task MigrateToFirstAsync(ServiceProvider services, string connectionString)
    {
        await ExecuteAsync(connectionString, "CREATE SCHEMA t_acme");
        await using (var scope = services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(_tenant))
        {
            var context = scope.ServiceProvider.GetRequiredService<NotesDbContext>();
            await context.GetService<IMigrator>().MigrateAsync(NotesDbContext.CreateNotesId, Cancellation);
        }

        await ExecuteAsync(connectionString, TenantSchemaMigrator.CreateVersionsTableSql);
        await InsertVersionAsync(connectionString, NotesDbContext.CreateNotesId);
    }

    private static Task InsertVersionAsync(string connectionString, string migration) =>
        ExecuteAsync(connectionString, $"""
            INSERT INTO public.tenant_schema_versions
            VALUES ('t_acme', 'NotesDbContext', '{_tenant.Id}', 'acme', '{migration}', '2026-01-01T00:00:00Z')
            """);

    private static Task<string> VersionRowAsync(string connectionString, string schema) =>
        ScalarAsync(connectionString, $"""
            SELECT tenant_id || '|' || tenant_key || '|' || db_context || '|' || last_migration || '|'
                   || to_char(migrated_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"')
            FROM public.tenant_schema_versions WHERE schema_name = '{schema}'
            """);

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task<string> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync(Cancellation), CultureInfo.InvariantCulture)!;
    }

    /// <summary>Records the category of every log entry, at every level.</summary>
    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _categories = new();
        private readonly ConcurrentQueue<(LogLevel, string, Exception?)> _entries = new();

        public IReadOnlyCollection<string> Categories => _categories.ToArray();

        public IReadOnlyCollection<(LogLevel Level, string Message, Exception? Exception)> Entries => _entries.ToArray();

        public void Clear() => _categories.Clear();

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(categoryName, _categories, _entries);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(
            string category,
            ConcurrentQueue<string> categories,
            ConcurrentQueue<(LogLevel, string, Exception?)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                categories.Enqueue(category);
                entries.Enqueue((logLevel, formatter(state, exception), exception));
            }
        }
    }
}
