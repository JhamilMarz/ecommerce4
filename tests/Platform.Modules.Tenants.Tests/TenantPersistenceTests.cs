using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Persistence;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Platform.Modules.Tenants.Tests;

public sealed class TenantPersistenceTests(PostgresFixture postgres)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrate_EmptyDatabase_StoresAndReadsTenantWithUniqueKey()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var services = Services(connectionString);
        var tenant = TenantTests.Create();
        tenant.Suspend();

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TenantsDbContext>();
            await db.Database.MigrateAsync(Cancellation);
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(Cancellation);
        }

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TenantsDbContext>();
            var stored = await db.Tenants.AsNoTracking().SingleAsync(Cancellation);
            Assert.Equivalent(tenant, stored, strict: true);
            Assert.Equal(TenantStatus.Suspended, stored.Status);

            db.Tenants.Add(TenantTests.Create(name: "Other"));
            var failure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Cancellation));
            var postgresFailure = Assert.IsType<PostgresException>(failure.InnerException);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, postgresFailure.SqlState);
            Assert.Equal("ix_tenants_key", postgresFailure.ConstraintName);
        }
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_CreatesExpectedColumns()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var services = Services(connectionString);
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TenantsDbContext>().Database.MigrateAsync(Cancellation);

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var command = dataSource.CreateCommand(
            """
            SELECT column_name || ' ' || data_type || coalesce('(' || character_maximum_length || ')', '')
            FROM information_schema.columns
            WHERE table_schema = 'tenants' AND table_name = 'tenants'
            ORDER BY ordinal_position
            """);
        var columns = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(Cancellation))
        {
            while (await reader.ReadAsync(Cancellation))
            {
                columns.Add(reader.GetString(0));
            }
        }

        Assert.Equal(
            [
                "created_at timestamp with time zone",
                "id uuid",
                "key character varying(30)",
                "local_currency character(3)",
                "locale character varying(35)",
                "name character varying(200)",
                "reference_currency character(3)",
                "status character varying(20)",
                "time_zone character varying(64)",
            ],
            columns.Order(StringComparer.Ordinal));
    }

    private static ServiceProvider Services(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = connectionString })
            .Build();
        var services = new ServiceCollection();
        new TenantsModule().AddServices(services, configuration);
        return services.BuildServiceProvider();
    }
}
