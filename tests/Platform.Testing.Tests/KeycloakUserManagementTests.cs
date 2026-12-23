using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Platform.Testing.Tests.KeycloakAdminApi;

namespace Platform.Testing.Tests;

/// <summary>What the realm lets the provisioner and the users do with users (ADR-0015).</summary>
[Trait("Category", "E2E")]
[Collection(KeycloakGroup.Name)]
public sealed class KeycloakUserManagementTests(KeycloakFixture keycloak)
{
    private const int MaxFailedLogins = 40;

    private readonly string _key = NewKey();
    private readonly string _credential = Guid.NewGuid().ToString("N");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private string Username => $"member-{_key}";

    [Fact]
    public async Task Should_ManageTenantUser_When_ProvisionerCallsAdminApi()
    {
        using var provisioner = await CreateProvisionerAsync();
        using var organization = await provisioner.CreateOrganizationAsync(_key);
        Assert.Equal(HttpStatusCode.Created, organization.StatusCode);

        var id = await provisioner.CreateUserAsync(_key, _credential);
        using var member = await provisioner.PostAsJsonAsync(
            Path($"organizations/{organization.Headers.Location!.Segments[^1]}/members"),
            id,
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, member.StatusCode);

        using var update = await provisioner.PutAsJsonAsync(Path($"users/{id}"), new { firstName = "Changed" }, Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        Assert.Equal("Changed", (string?)(await GetAsync(provisioner, $"users/{id}"))["firstName"]);

        var session = await keycloak.LogInAsync(Username, _credential, Cancellation);
        using var logout = await provisioner.PostAsync(Path($"users/{id}/logout"), null, Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Null(await keycloak.RefreshAsync(session.RefreshToken, Cancellation));

        using var disable = await provisioner.PutAsJsonAsync(Path($"users/{id}"), new { enabled = false }, Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, disable.StatusCode);
        Assert.False((bool)(await GetAsync(provisioner, $"users/{id}"))["enabled"]!);

        using var delete = await provisioner.DeleteAsync(Path($"users/{id}"), Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        using var deleted = await provisioner.GetAsync(Path($"users/{id}"), Cancellation);
        Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
    }

    [Fact]
    public async Task Should_EmailInSpanish_When_ProvisionerRequestsActionsForSpanishUser()
    {
        var recipient = $"member@{_key}.test";
        using var provisioner = await CreateProvisionerAsync();
        var id = await provisioner.CreateUserAsync(_key, _credential, new() { ["locale"] = ["es"] });

        string[] actions = ["UPDATE_PASSWORD", "VERIFY_EMAIL"];
        using var response = await provisioner.PutAsJsonAsync(
            Path($"users/{id}/execute-actions-email"),
            actions,
            Cancellation);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var email = Assert.Single(await keycloak.GetEmailsAsync(recipient, Cancellation));
        Assert.Equal(KeycloakFixture.SenderAddress, email.From);
        Assert.Equal([recipient], email.To);
        // Subject of the Spanish theme of Keycloak; the English one is "Update Your Account".
        Assert.Equal("Actualiza tu cuenta", email.Subject);
        Assert.Contains($"/realms/{KeycloakFixture.Realm}/login-actions/action-token", email.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Forbid_When_ProvisionerActsOnSuperadmin()
    {
        var superadmin = await GetSuperadminIdAsync();
        using var provisioner = await CreateProvisionerAsync();

        await AssertCannotTakeOverAsync(provisioner, superadmin);
    }

    [Fact]
    public async Task Should_Forbid_When_ProvisionerAssignsPlatformAdmin()
    {
        using var admin = await CreateMasterAdminAsync();
        using var provisioner = await CreateProvisionerAsync();
        var id = await provisioner.CreateUserAsync(_key, _credential);
        var role = await GetAsync(admin, "roles/platform-admin");

        using var response = await provisioner.PostAsJsonAsync(
            Path($"users/{id}/role-mappings/realm"),
            new[] { role },
            Cancellation);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var assigned = await GetAsync(admin, $"users/{id}/role-mappings/realm");
        Assert.DoesNotContain(assigned.AsArray(), item => (string?)item!["name"] == "platform-admin");
    }

    [Fact]
    public async Task Should_Forbid_When_TenantUserCallsAdminApi()
    {
        // The built-in public client admin-cli gives any user of the realm a token that the Admin API reads.
        var superadmin = await GetSuperadminIdAsync();
        using var provisioner = await CreateProvisionerAsync();
        var id = await provisioner.CreateUserAsync(_key, _credential);
        using var user = keycloak.CreateAdminApiClient(await GetAdminCliTokenAsync());

        await AssertCannotTakeOverAsync(user, superadmin);

        using var other = await user.GetAsync(Path($"users/{id}"), Cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        using var list = await user.GetAsync(Path("users"), Cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
    }

    [Fact]
    public async Task Should_KeepRoles_When_UserEditsOwnProfile()
    {
        string[] roles = [Guid.NewGuid().ToString(), Guid.NewGuid().ToString()];
        using var provisioner = await CreateProvisionerAsync();
        var id = await provisioner.CreateUserAsync(
            _key,
            _credential,
            new() { ["locale"] = ["es"], ["zoneinfo"] = ["America/Lima"], ["roles"] = roles });
        await AssertAttributesAsync(provisioner, id, "es", "America/Lima", roles);

        using var account = new HttpClient { BaseAddress = new Uri($"{keycloak.Authority}/account/") };
        account.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await keycloak.GetUserTokenAsync(Username, _credential, Cancellation));
        account.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var profile = await GetAsync(account, "");
        Assert.Null(profile["attributes"]!["roles"]);

        // Allowed change: proves that the account API works, so the refusal below is about the roles.
        profile["attributes"]!["zoneinfo"] = new JsonArray("Europe/Madrid");
        using var allowed = await account.PostAsJsonAsync(Path(""), profile, Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        await AssertAttributesAsync(provisioner, id, "es", "Europe/Madrid", roles);

        // Keycloak may refuse the request or ignore the attribute: only the stored value matters.
        profile["attributes"]!["roles"] = new JsonArray(Guid.NewGuid().ToString());
        using var forbidden = await account.PostAsJsonAsync(Path(""), profile, Cancellation);
        await AssertAttributesAsync(provisioner, id, "es", "Europe/Madrid", roles);
    }

    [Fact]
    public async Task Should_LockUserTemporarily_When_LoginsFailRepeatedly()
    {
        using var admin = await CreateMasterAdminAsync();
        var id = await admin.CreateUserAsync(_key, _credential);
        await keycloak.LogInAsync(Username, _credential, Cancellation);

        for (var attempt = 0; attempt < MaxFailedLogins && !await IsLockedAsync(admin, id); attempt++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => keycloak.LogInAsync(Username, "wrong", Cancellation));
        }

        Assert.True(await IsLockedAsync(admin, id));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => keycloak.LogInAsync(Username, _credential, Cancellation));

        // A permanent lockout would disable the user; a temporary one ends by itself, here by clearing it.
        Assert.True((bool)(await GetAsync(admin, $"users/{id}"))["enabled"]!);
        using var clear = await admin.DeleteAsync(Path($"attack-detection/brute-force/users/{id}"), Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, clear.StatusCode);
        await keycloak.LogInAsync(Username, _credential, Cancellation);
    }

    private static async Task<JsonNode> GetAsync(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<JsonNode>(Path(path), Cancellation))!;

    private static async Task<bool> IsLockedAsync(HttpClient admin, string id) =>
        (bool)(await GetAsync(admin, $"attack-detection/brute-force/users/{id}"))["disabled"]!;

    private static async Task AssertAttributesAsync(
        HttpClient client,
        string id,
        string locale,
        string zone,
        string[] roles)
    {
        var attributes = (await GetAsync(client, $"users/{id}"))["attributes"];
        Assert.Equal([locale], attributes!["locale"].Deserialize<string[]>()!);
        Assert.Equal([zone], attributes["zoneinfo"].Deserialize<string[]>()!);
        Assert.Equal(roles.Order(), attributes["roles"].Deserialize<string[]>()!.Order());
    }

    private async Task AssertCannotTakeOverAsync(HttpClient client, string superadmin)
    {
        using var read = await client.GetAsync(Path($"users/{superadmin}"), Cancellation);
        using var edit = await client.PutAsJsonAsync(
            Path($"users/{superadmin}"),
            new { email = $"{_key}@example.test" },
            Cancellation);
        using var reset = await client.PutAsJsonAsync(
            Path($"users/{superadmin}/reset-password"),
            new { type = "password", value = _credential, temporary = false },
            Cancellation);
        using var impersonate = await client.PostAsync(Path($"users/{superadmin}/impersonation"), null, Cancellation);

        Assert.Equal(
            [HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden],
            [read.StatusCode, edit.StatusCode, reset.StatusCode, impersonate.StatusCode]);
        await keycloak.LogInAsync(KeycloakFixture.SuperadminUsername, keycloak.SuperadminPassword, Cancellation);
    }

    private async Task<HttpClient> CreateProvisionerAsync() =>
        keycloak.CreateAdminApiClient(await keycloak.GetProvisionerTokenAsync(Cancellation));

    private async Task<HttpClient> CreateMasterAdminAsync() =>
        keycloak.CreateAdminApiClient(await keycloak.GetAdminTokenAsync(Cancellation));

    private async Task<string> GetSuperadminIdAsync()
    {
        using var admin = await CreateMasterAdminAsync();
        var users = await GetAsync(admin, $"users?username={KeycloakFixture.SuperadminUsername}&exact=true");
        return (string)Assert.Single(users.AsArray())!["id"]!;
    }

    private async Task<string> GetAdminCliTokenAsync()
    {
        using var client = new HttpClient();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "admin-cli",
            ["username"] = Username,
            ["password"] = _credential,
        });
        using var response = await client.PostAsync(
            new Uri($"{keycloak.Authority}/protocol/openid-connect/token"),
            form,
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (string)(await response.Content.ReadFromJsonAsync<JsonNode>(Cancellation))!["access_token"]!;
    }
}
