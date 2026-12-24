using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Docker.DotNet.Models;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Xunit;

namespace Platform.Testing;

/// <summary>Tokens of one login of a realm user.</summary>
public sealed record KeycloakTokens(string AccessToken, string RefreshToken);

/// <summary>
/// One Keycloak container with the realm <c>platform</c> of deploy/keycloak, imported at startup, and one Mailpit
/// container that receives its emails, with their ports published on 127.0.0.1 only. Slow (about 30 s): use it only
/// in tests tagged <c>[Trait("Category", "E2E")]</c>, as <c>IClassFixture</c> or <c>ICollectionFixture</c> (several
/// classes, one container) so other runs never start it.
/// </summary>
public sealed partial class KeycloakFixture : IAsyncLifetime
{
    /// <summary>Must match the keycloak service of deploy/docker-compose.yml.</summary>
    public const string Image = "quay.io/keycloak/keycloak:26.8.2";

    /// <summary>Realm created by the import.</summary>
    public const string Realm = "platform";

    /// <summary>Public client with the password grant, for tests.</summary>
    public const string DevClientId = "platform-dev";

    /// <summary>Confidential client of the service account that manages organizations and tenant users.</summary>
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

    /// <summary>Host ports of both containers.</summary>
    internal IReadOnlyList<int> PublishedPorts =>
    [
        BaseAddress.Port,
        _container!.GetMappedPublicPort(ManagementPort),
        MailpitAddress.Port,
    ];

    /// <summary>Issuer and authority of the tokens of the realm.</summary>
    public Uri Authority => new(BaseAddress, $"realms/{Realm}");

    /// <summary>Starts the containers and waits until the realm is imported. xUnit calls it before the first test.</summary>
    public async ValueTask InitializeAsync()
    {
        try
        {
            var network = await StartMailpitAsync();
            var builder = new ContainerBuilder(Image)
                .WithNetwork(network)
                .WithEnvironment("KEYCLOAK_SMTP_HOST", MailpitHost)
                .WithEnvironment("KEYCLOAK_SMTP_PORT", SmtpPort.ToString(CultureInfo.InvariantCulture))
                .WithEnvironment("KEYCLOAK_SMTP_FROM", SenderAddress)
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
                .WithCreateParameterModifier(parameters => RestrictHost(parameters, MemoryLimitBytes))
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
                $"Docker is required to run these tests. Could not start {MailpitImage} and {Image}: {exception.Message}",
                exception);
        }
    }

    /// <summary>Access token of a realm user through the client <c>platform-dev</c> (password grant).</summary>
    public async Task<string> GetUserTokenAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default) =>
        (await LogInAsync(username, password, cancellationToken)).AccessToken;

    /// <summary>Access and refresh token of a realm user through the client <c>platform-dev</c> (password grant).</summary>
    public async Task<KeycloakTokens> LogInAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        var (status, body) = await PostTokenRequestAsync(
            Realm,
            new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = DevClientId,
                ["username"] = username,
                ["password"] = password,
            },
            cancellationToken);
        return ReadTokens(status, body);
    }

    /// <summary>
    /// New tokens for a refresh token of <see cref="LogInAsync"/>, or <c>null</c> when Keycloak rejects the grant
    /// (<c>invalid_grant</c>: session ended, user or organization disabled). Any other failure throws.
    /// </summary>
    public async Task<KeycloakTokens?> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var (status, body) = await PostTokenRequestAsync(
            Realm,
            new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = DevClientId,
                ["refresh_token"] = refreshToken,
            },
            cancellationToken);
        if (status == HttpStatusCode.BadRequest && IsInvalidGrant(body))
        {
            return null;
        }

        return ReadTokens(status, body);
    }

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

    /// <summary>Access token of the master realm admin, for what the provisioner may not do in the Admin API.</summary>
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

    /// <summary>Removes the containers and their network. xUnit calls it after the last test.</summary>
    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        if (_container is not null)
        {
            await _container.DisposeAsync();
            _container = null;
        }

        await DisposeMailpitAsync();
    }

    private static string NewCredential() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    /// <summary>
    /// Limits the memory and publishes the ports on loopback only: Docker's default is every interface, which would
    /// show the emails of a test run (Mailpit has no authentication) to the local network.
    /// </summary>
    private static void RestrictHost(CreateContainerParameters parameters, long memoryBytes)
    {
        parameters.HostConfig!.Memory = memoryBytes;
        foreach (var binding in parameters.HostConfig.PortBindings.Values.SelectMany(bindings => bindings))
        {
            binding.HostIP = "127.0.0.1";
        }
    }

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

    private static bool IsInvalidGrant(string body)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty("error", out var error) && error.GetString() == "invalid_grant";
    }

    private static KeycloakTokens ReadTokens(HttpStatusCode status, string body)
    {
        EnsureSuccess(status, body);
        using var json = JsonDocument.Parse(body);
        return new KeycloakTokens(ReadString(json, "access_token"), ReadString(json, "refresh_token"));
    }

    private static string ReadString(JsonDocument json, string property) =>
        json.RootElement.GetProperty(property).GetString()
            ?? throw new InvalidOperationException($"The token response has no {property}.");

    private static void EnsureSuccess(HttpStatusCode status, string body)
    {
        if (status != HttpStatusCode.OK)
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"Token request failed ({(int)status}): {body}"));
        }
    }

    private async Task<string> RequestTokenAsync(
        string realm,
        Dictionary<string, string> form,
        CancellationToken cancellationToken)
    {
        var (status, body) = await PostTokenRequestAsync(realm, form, cancellationToken);
        EnsureSuccess(status, body);
        using var json = JsonDocument.Parse(body);
        return ReadString(json, "access_token");
    }

    private async Task<(HttpStatusCode Status, string Body)> PostTokenRequestAsync(
        string realm,
        Dictionary<string, string> form,
        CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(form);
        using var response = await _http.PostAsync(
            new Uri(BaseAddress, $"realms/{realm}/protocol/openid-connect/token"),
            content,
            cancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }
}
