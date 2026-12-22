using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Testing;

namespace Platform.MultiTenancy.Tests;

public sealed class TenantMigrationTimeoutTests(PostgresFixture postgres)
{
    private static readonly TenantInfo _tenant = new(Guid.Parse("0f8b6a52-3c1d-4e7a-9b2f-5d4c3a2b1e0f"), "acme");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MigrateAsync_MigrationLongerThanCommandTimeout_Succeeds()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);

        // Every CREATE TABLE, so also those of the EF migrations, takes longer than the command timeout.
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(Cancellation);
            await using var command = new NpgsqlCommand(
                """
                CREATE FUNCTION public.slow_ddl() RETURNS event_trigger LANGUAGE plpgsql
                    AS $$ BEGIN PERFORM pg_catalog.pg_sleep(1.5); END $$;
                CREATE EVENT TRIGGER slow_ddl ON ddl_command_start WHEN TAG IN ('CREATE TABLE')
                    EXECUTE FUNCTION public.slow_ddl();
                """,
                connection);
            await command.ExecuteNonQueryAsync(Cancellation);
        }

        await using var provider = BuildProvider(connectionString);
        var migrator = provider.GetRequiredService<ITenantSchemaMigrator>();

        Assert.True(await migrator.MigrateAsync<NotesDbContext>(_tenant, Cancellation));
    }

    [Fact]
    public async Task MigrateAsync_LockWaitLongerThanCommandTimeout_Succeeds()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var provider = BuildProvider(connectionString);
        var migrator = provider.GetRequiredService<ITenantSchemaMigrator>();

        // Plays another instance that is migrating the same schema.
        await using var holder = new NpgsqlConnection(connectionString);
        await holder.OpenAsync(Cancellation);
        await using var lockCommand = new NpgsqlCommand(
            $"SELECT pg_advisory_lock({TenantSchemaMigrator.SchemaLockNamespace}, hashtext('{_tenant.Schema}'))",
            holder);
        await lockCommand.ExecuteNonQueryAsync(Cancellation);

        var migration = migrator.MigrateAsync<NotesDbContext>(_tenant, Cancellation);
        await Task.Delay(TimeSpan.FromSeconds(3), Cancellation);
        Assert.False(migration.IsCompleted);

        // Ends the session, so PostgreSQL releases the lock (a pooled connection would keep it).
        NpgsqlConnection.ClearPool(holder);
        await holder.CloseAsync();

        Assert.True(await migration.WaitAsync(TimeSpan.FromSeconds(30), Cancellation));
    }

    private static ServiceProvider BuildProvider(string connectionString)
    {
        var shortTimeout = new NpgsqlConnectionStringBuilder(connectionString) { CommandTimeout = 1 }.ConnectionString;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTenantDbContext<NotesDbContext>(shortTimeout);
        return services.BuildServiceProvider();
    }
}
