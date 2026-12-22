using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Platform.MultiTenancy.Tests;

public sealed class TenantSearchPathTests(PostgresFixture postgres)
{
    private static readonly TenantInfo _tenantA = new(Guid.NewGuid(), "tenant_a");
    private static readonly TenantInfo _tenantB = new(Guid.NewGuid(), "tenant_b");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Query_TwoTenantsSameConnectionString_EachReadsOnlyItsSchema()
    {
        var connectionString = await CreateTenantDatabaseAsync();
        await using var services = BuildServices(connectionString);
        var scopes = services.GetRequiredService<IServiceScopeFactory>();

        await using var scopeA = scopes.CreateTenantScope(_tenantA);
        await using var scopeB = scopes.CreateTenantScope(_tenantB);
        var contextA = scopeA.ServiceProvider.GetRequiredService<ItemsDbContext>();
        var contextB = scopeB.ServiceProvider.GetRequiredService<ItemsDbContext>();

        Assert.Equal(["a1", "a2"], await NamesAsync(contextA));
        Assert.Equal(["b1"], await NamesAsync(contextB));
        Assert.Equal(contextA.Database.GetConnectionString(), contextB.Database.GetConnectionString());
        Assert.Same(contextA.Model, contextB.Model);
    }

    [Fact]
    public async Task Query_Sync_UsesTenantSchema()
    {
        var connectionString = await CreateTenantDatabaseAsync();
        await using var services = BuildServices(connectionString);
        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(_tenantB);
        var context = scope.ServiceProvider.GetRequiredService<ItemsDbContext>();

        var names = context.Items.AsNoTracking().OrderBy(item => item.Name).Select(item => item.Name).ToList();

        Assert.Equal(["b1"], names);
    }

    [Fact]
    public async Task SearchPath_IsTenantSchemaOnly()
    {
        var connectionString = await CreateTenantDatabaseAsync();
        await using var services = BuildServices(connectionString);
        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<ItemsDbContext>();

        var (_, schemas) = await SessionAsync(context);

        // public exists but is not in the path: an unqualified table never resolves to another schema.
        Assert.Equal("t_tenant_a", schemas);
    }

    [Fact]
    public async Task PooledConnection_ReusedForOtherTenant_UsesNewSchemaAndResetsPrevious()
    {
        var connectionString = new NpgsqlConnectionStringBuilder(await CreateTenantDatabaseAsync())
        {
            MaxPoolSize = 1,
        }.ConnectionString;
        await using var services = BuildServices(connectionString);
        var scopes = services.GetRequiredService<IServiceScopeFactory>();

        int backendA;
        await using (var scopeA = scopes.CreateTenantScope(_tenantA))
        {
            var context = scopeA.ServiceProvider.GetRequiredService<ItemsDbContext>();
            (backendA, var schemasA) = await SessionAsync(context);
            Assert.Equal("t_tenant_a", schemasA);
        }

        // Same physical connection, opened without the interceptor: Npgsql reset the session on return to the pool.
        await using (var raw = new NpgsqlConnection(connectionString))
        {
            await raw.OpenAsync(Cancellation);
            Assert.Equal(backendA, int.Parse(await ScalarAsync(raw, "SELECT pg_backend_pid()"), CultureInfo.InvariantCulture));
            Assert.Equal("\"$user\", public", await ScalarAsync(raw, "SHOW search_path"));
        }

        await using var scopeB = scopes.CreateTenantScope(_tenantB);
        var contextB = scopeB.ServiceProvider.GetRequiredService<ItemsDbContext>();
        var (backendB, schemasB) = await SessionAsync(contextB);

        Assert.Equal(backendA, backendB);
        Assert.Equal("t_tenant_b", schemasB);
        Assert.Equal(["b1"], await NamesAsync(contextB));
    }

    [Fact]
    public async Task Query_NoTenant_ThrowsBeforeConnectionOpens()
    {
        var connectionString = await CreateTenantDatabaseAsync();
        await using var services = BuildServices(connectionString);
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ItemsDbContext>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => NamesAsync(context));
        Assert.Throws<InvalidOperationException>(() => context.Items.ToList());
        Assert.Equal(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }

    [Fact]
    public async Task OpenConnectionAsync_NoTenant_ThrowsAndStaysClosed()
    {
        var connectionString = await CreateTenantDatabaseAsync();
        await using var services = BuildServices(connectionString);
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ItemsDbContext>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.Database.OpenConnectionAsync(Cancellation));

        Assert.Equal(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }

    [Fact]
    public async Task ConnectionOpenedAsync_SetSearchPathFails_Propagates()
    {
        var interceptor = new TenantSearchPathInterceptor(new FixedTenantContext(_tenantA));

        // A connection that was never opened cannot run the command: the failure must not be swallowed.
        await using var closed = new NpgsqlConnection("Host=localhost;Database=unused");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => interceptor.ConnectionOpenedAsync(closed, null!, Cancellation));
    }

    [Fact]
    public async Task ConnectionOpenedAsync_NoTenant_Throws()
    {
        var interceptor = new TenantSearchPathInterceptor(new FixedTenantContext(null));
        await using var closed = new NpgsqlConnection("Host=localhost;Database=unused");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => interceptor.ConnectionOpenedAsync(closed, null!, Cancellation));
    }

    [Fact]
    public async Task PresetSearchPathInConnectionString_StillEndsInTenantSchema()
    {
        var connectionString = new NpgsqlConnectionStringBuilder(await CreateTenantDatabaseAsync())
        {
            SearchPath = "public",
        }.ConnectionString;
        await using var services = BuildServices(connectionString);
        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<ItemsDbContext>();

        var (_, schemas) = await SessionAsync(context);

        Assert.Equal("t_tenant_a", schemas);
        Assert.Equal(["a1", "a2"], await NamesAsync(context));
    }

    [Theory]
    [InlineData("No Reset On Close=true")]
    [InlineData("Multiplexing=true")]
    public void AddTenantDbContext_UnsafeConnectionString_Throws(string option)
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<ArgumentException>(
            () => services.AddTenantDbContext<ItemsDbContext>("Host=localhost;" + option));

        Assert.Equal("connectionString", exception.ParamName);
    }

    [Fact]
    public void AddTenantDbContext_BadArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => MultiTenancyExtensions.AddTenantDbContext<ItemsDbContext>(null!, "Host=x"));
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddTenantDbContext<ItemsDbContext>(" "));
    }

    private static ServiceProvider BuildServices(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTenantDbContext<ItemsDbContext>(connectionString);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task<List<string>> NamesAsync(ItemsDbContext context) =>
        await context.Items.AsNoTracking().OrderBy(item => item.Name).Select(item => item.Name).ToListAsync(Cancellation);

    /// <summary>Backend pid and schemas of the search path, read on the connection of the context.</summary>
    private static async Task<(int Backend, string Schemas)> SessionAsync(ItemsDbContext context)
    {
        await context.Database.OpenConnectionAsync(Cancellation);
        try
        {
            var connection = context.Database.GetDbConnection();
            var backend = int.Parse(await ScalarAsync(connection, "SELECT pg_backend_pid()"), CultureInfo.InvariantCulture);
            var schemas = await ScalarAsync(connection, "SELECT array_to_string(current_schemas(false), ',')");
            return (backend, schemas);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    private static async Task<string> ScalarAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(Cancellation), CultureInfo.InvariantCulture)!;
    }

    /// <summary>New database with the tables of both tenants, created without the interceptor (E03-T008 does it).</summary>
    private async Task<string> CreateTenantDatabaseAsync()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE public.items (id int PRIMARY KEY, name text NOT NULL);
            INSERT INTO public.items VALUES (1, 'public');
            CREATE SCHEMA t_tenant_a;
            CREATE TABLE t_tenant_a.items (id int PRIMARY KEY, name text NOT NULL);
            INSERT INTO t_tenant_a.items VALUES (1, 'a1'), (2, 'a2');
            CREATE SCHEMA t_tenant_b;
            CREATE TABLE t_tenant_b.items (id int PRIMARY KEY, name text NOT NULL);
            INSERT INTO t_tenant_b.items VALUES (1, 'b1');
            """;
        await command.ExecuteNonQueryAsync(Cancellation);
        return connectionString;
    }
}

internal sealed class FixedTenantContext(TenantInfo? tenant) : ITenantContext
{
    public TenantInfo? Tenant { get; } = tenant;

    public void SetTenant(TenantInfo tenant) => throw new NotSupportedException();
}

/// <summary>Product-like context: unqualified table, one model for every tenant.</summary>
internal sealed class ItemsDbContext(DbContextOptions<ItemsDbContext> options) : DbContext(options)
{
    public DbSet<Item> Items => Set<Item>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Item>(item =>
        {
            item.ToTable("items");
            item.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
            item.Property(i => i.Name).HasColumnName("name");
        });
}

internal sealed class Item
{
    public int Id { get; set; }

    public required string Name { get; set; }
}
