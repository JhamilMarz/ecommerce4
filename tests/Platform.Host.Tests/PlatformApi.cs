using System.Diagnostics;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Auth;
using Platform.Testing;

namespace Platform.Host.Tests;

/// <summary>
/// The real host with a migrated database and <see cref="FakeKeycloak"/>, for endpoint tests. Shared by the tests
/// of one class (<c>IClassFixture</c>): each test uses its own tenant keys.
/// </summary>
public sealed class PlatformApi(PostgresFixture postgres) : IAsyncLifetime
{
    /// <summary>Role with <c>tenants.settings.read</c> in every tenant.</summary>
    public static readonly Guid SettingsReaderRole = Guid.Parse("11111111-1111-1111-1111-111111111111");

    /// <summary>Role with <c>tenants.settings.update</c> in every tenant.</summary>
    public static readonly Guid SettingsEditorRole = Guid.Parse("22222222-2222-2222-2222-222222222222");

    /// <summary>Role with <c>identity.users.invite</c> in every tenant.</summary>
    public static readonly Guid UserInviterRole = Guid.Parse("33333333-3333-3333-3333-333333333333");

    /// <summary>Role with <c>identity.users.read</c> in every tenant.</summary>
    public static readonly Guid UserReaderRole = Guid.Parse("44444444-4444-4444-4444-444444444444");

    /// <summary>Role with <c>identity.users.update</c> in every tenant.</summary>
    public static readonly Guid UserUpdaterRole = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private readonly HostFactory _factory = new();
    private WebApplicationFactory<Program>? _host;
    private NpgsqlDataSource? _database;

    public FakeKeycloak Keycloak { get; } = new();

    /// <summary>What the host logged since it started.</summary>
    public RecordedLogs Logs { get; } = new();

    /// <summary>Database <c>platform</c>, to arrange and check rows with SQL.</summary>
    public NpgsqlDataSource Database => _database!;

    public async ValueTask InitializeAsync()
    {
        var connectionString = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        _database = NpgsqlDataSource.Create(connectionString);
        _host = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Platform", connectionString);
            builder.ConfigureLogging(logging => logging
                .AddProvider(Logs)
                .AddFilter<RecordedLogs>(null, LogLevel.Trace));
            builder.ConfigureTestServices(services =>
            {
                // The host has no permission source until E06.
                services.AddSingleton<IPermissionSource, FakePermissions>();
                services.ConfigureAll<HttpClientFactoryOptions>(
                    options => options.HttpMessageHandlerBuilderActions.Add(
                        handlers => handlers.PrimaryHandler = Keycloak));
            });
        });

        await WaitUntilReadyAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        await _factory.DisposeAsync();
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }

        Keycloak.Dispose();
        Logs.Dispose();
    }

    public HttpClient CreateAnonymousClient() => _host!.CreateClient();

    public HttpClient CreatePlatformAdminClient() =>
        CreateClient(_factory.Issuer.CreatePlatformAdminToken(Guid.NewGuid()));

    public HttpClient CreateTenantUserClient() =>
        CreateClient(_factory.Issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", Guid.NewGuid()));

    public HttpClient CreateTenantUserClient(Guid tenantId, params Guid[] roleIds) =>
        CreateClient(_factory.Issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", tenantId, roleIds));

    /// <summary>As <see cref="CreateTenantUserClient(Guid, Guid[])"/>, for a known user.</summary>
    public HttpClient CreateClientOfUser(Guid userId, Guid tenantId, params Guid[] roleIds) =>
        CreateClient(_factory.Issuer.CreateTenantUserToken(userId, "acme", tenantId, roleIds));

    private HttpClient CreateClient(string token)
    {
        var client = _host!.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // The host migrates the module schemas in the background.
    private async Task WaitUntilReadyAsync()
    {
        using var client = CreateAnonymousClient();
        var waited = Stopwatch.StartNew();
        while (true)
        {
            using var response = await client.GetAsync(
                new Uri("/health/ready", UriKind.Relative),
                TestContext.Current.CancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The host did not become ready.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    private sealed class FakePermissions : IPermissionSource
    {
        public Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> GetRolePermissionsAsync(
            Guid tenantId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlySet<string>>>(
                new Dictionary<Guid, IReadOnlySet<string>>
                {
                    [SettingsReaderRole] = new HashSet<string> { "tenants.settings.read" },
                    [SettingsEditorRole] = new HashSet<string> { "tenants.settings.update" },
                    [UserInviterRole] = new HashSet<string> { "identity.users.invite" },
                    [UserReaderRole] = new HashSet<string> { "identity.users.read" },
                    [UserUpdaterRole] = new HashSet<string> { "identity.users.update" },
                });
    }
}
