using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Tenants.Persistence;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Platform.Modules.Tenants.Tests;

/// <summary>
/// Migrated database of the module, shared by the tests of one class (<c>IClassFixture</c>): each test uses its own
/// tenant keys.
/// </summary>
public sealed class TenantsDatabase(PostgresFixture postgres) : IAsyncLifetime
{
    private ServiceProvider? _services;

    public async ValueTask InitializeAsync()
    {
        _services = Services(await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken));
        await using var scope = CreateScope();
        await Context(scope).Database.MigrateAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }
    }

    /// <summary>The services of one request.</summary>
    public AsyncServiceScope CreateScope() => _services!.CreateAsyncScope();

    internal static TenantsDbContext Context(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<TenantsDbContext>();

    internal static ServiceProvider Services(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = connectionString })
            .Build();
        var services = new ServiceCollection();
        new TenantsModule().AddServices(services, configuration);
        return services.BuildServiceProvider();
    }
}
