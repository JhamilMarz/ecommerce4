using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Xunit;

namespace Platform.Testing;

/// <summary>
/// One Keycloak container with the realm <c>platform</c> of deploy/keycloak, imported at startup. Slow (about a
/// minute): use it only in tests tagged <c>[Trait("Category", "E2E")]</c>. Register it with
/// <c>[assembly: AssemblyFixture(typeof(KeycloakFixture))]</c> or as a class fixture.
/// </summary>
public sealed class KeycloakFixture : IAsyncLifetime
{
    /// <summary>Must match the keycloak service of deploy/docker-compose.yml.</summary>
    public const string Image = "quay.io/keycloak/keycloak:26.8.2";

    /// <summary>Realm created by the import.</summary>
    public const string Realm = "platform";

    /// <summary>Public client with the password grant, for tests.</summary>
    public const string DevClientId = "platform-dev";

    /// <summary>Confidential client of the service account that creates organizations.</summary>
    public const string ProvisionerClientId = "platform-provisioner";

    /// <summary>User with the realm role <c>platform-admin</c>.</summary>
    public const string SuperadminUsername = "superadmin";

    private const string RealmFileName = "platform-realm.json";
    private const long MemoryLimitBytes = 768L * 1024 * 1024;
    private const int HttpPort = 8080;
    private const int ManagementPort = 9000;

    private readonly string? _dockerEndpoint;
    private readonly HttpClient _http = new();
    private IContainer? _container;

    /// <summary>Uses the Docker daemon of the current environment.</summary>
    public KeycloakFixture()
    {
    }

    internal KeycloakFixture(string dockerEndpoint) => _dockerEndpoint = dockerEndpoint;

    /// <summary>Generated at each start; the realm import receives it as <c>KEYCLOAK_PROVISIONER_SECRET</c>.</summary>
    public string ProvisionerSecret { get; } = NewCredential();

    /// <summary>Generated at each start; the realm import receives it as <c>KEYCLOAK_SUPERADMIN_PASSWORD</c>.</summary>
    public string SuperadminPassword { get; } = NewCredential();

    /// <summary>Generated password of the master realm user <c>admin</c>.</summary>
    public string AdminPassword { get; } = NewCredential();

    /// <summary>Base URL of the container, for example <c>http://localhost:49153</c>.</summary>
    public Uri BaseAddress => _container is null
        ? throw new InvalidOperationException("The Keycloak container is not started.")
        : new Uri($"http://{_container.Hostname}:{_container.GetMappedPublicPort(HttpPort)}");

    /// <summary>Issuer and authority of the tokens of the realm.</summary>
    public Uri Authority => new(BaseAddress, $"realms/{Realm}");

    /// <summary>Starts the container and waits until the realm is imported. xUnit calls it before the first test.</summary>
    public async ValueTask InitializeAsync()
    {
        try
        {
            var builder = new ContainerBuilder(Image)
                .WithCommand("start-dev", "--import-realm")
                .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
                .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", AdminPassword)
                .WithEnvironment("KC_HEALTH_ENABLED", "true")
                .WithEnvironment("KEYCLOAK_PROVISIONER_SECRET", ProvisionerSecret)
                .WithEnvironment("KEYCLOAK_SUPERADMIN_PASSWORD", SuperadminPassword)
                .WithResourceMapping(
                    File.ReadAllBytes(FindRealmFile()),
                    FilePath.Of($"/opt/keycloak/data/import/{RealmFileName}"))
                .WithPortBinding(HttpPort, assignRandomHostPort: true)
                .WithPortBinding(ManagementPort, assignRandomHostPort: true)
                .WithCreateParameterModifier(parameters => parameters.HostConfig!.Memory = MemoryLimitBytes)
                .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                    request => request.ForPort(ManagementPort).ForPath("/health/ready")));
            if (_dockerEndpoint is not null)
            {
                builder = builder.WithDockerEndpoint(_dockerEndpoint);
            }

            _container = builder.Build();
            await _container.StartAsync();
        }
        catch (Exception exception)
        {
            // Failing, not skipping: a green run must mean that the end-to-end tests ran.
            throw new InvalidOperationException(
                $"Docker is required to run these tests. Could not start the {Image} container: {exception.Message}",
                exception);
        }
    }

    /// <summary>Access token of a realm user through the client <c>platform-dev</c> (password grant).</summary>
    public Task<string> GetUserTokenAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default) =>
        RequestTokenAsync(
            Realm,
            new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = DevClientId,
                ["username"] = username,
                ["password"] = password,
            },
            cancellationToken);

    /// <summary>Access token of the service account <c>platform-provisioner</c> (client credentials).</summary>
    public Task<string> GetProvisionerTokenAsync(CancellationToken cancellationToken = default) =>
        RequestTokenAsync(
            Realm,
            new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = ProvisionerClientId,
                ["client_secret"] = ProvisionerSecret,
            },
            cancellationToken);

    /// <summary>Access token of the master realm admin, for the Admin API (create users and so on).</summary>
    public Task<string> GetAdminTokenAsync(CancellationToken cancellationToken = default) =>
        RequestTokenAsync(
            "master",
            new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = "admin-cli",
                ["username"] = "admin",
                ["password"] = AdminPassword,
            },
            cancellationToken);

    /// <summary>Removes the container. xUnit calls it after the last test.</summary>
    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        if (_container is not null)
        {
            await _container.DisposeAsync();
            _container = null;
        }
    }

    private static string NewCredential() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    private static string FindRealmFile()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "deploy", "keycloak", RealmFileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException($"deploy/keycloak/{RealmFileName} not found above the test output.");
    }

    private async Task<string> RequestTokenAsync(
        string realm,
        Dictionary<string, string> form,
        CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(form);
        using var response = await _http.PostAsync(
            new Uri(BaseAddress, $"realms/{realm}/protocol/openid-connect/token"),
            content,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"Token request failed ({(int)response.StatusCode}): {body}"));
        }

        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("The token response has no access_token.");
    }
}
