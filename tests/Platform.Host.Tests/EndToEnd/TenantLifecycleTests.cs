using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.Auth;

namespace Platform.Host.Tests.EndToEnd;

/// <summary>Tenant lifecycle against a real Keycloak and PostgreSQL. Slow: the gate skips <c>Category=E2E</c>.</summary>
[Trait("Category", "E2E")]
[Collection(RealPlatformGroup.Name)]
public sealed class TenantLifecycleTests(RealPlatform platform)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_CreateTheOrganizationWithTheTenantId_When_SuperadminCreatesATenant()
    {
        var key = NewKey();
        using var superadmin = await platform.CreateSuperadminClientAsync();

        var id = await CreateTenantAsync(superadmin, key);

        var organization = await platform.GetOrganizationAsync(id);
        Assert.Equal(key, organization["name"]!.GetValue<string>());
        Assert.Equal(key, organization["alias"]!.GetValue<string>());
        Assert.True(organization["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Should_ReadTheTenantOfTheToken_When_UserIsMember()
    {
        var key = NewKey();
        using var superadmin = await platform.CreateSuperadminClientAsync();
        var id = await CreateTenantAsync(superadmin, key);
        var (username, credential) = await platform.CreateMemberAsync(id);

        var token = await platform.Keycloak.GetUserTokenAsync(username, credential, Cancellation);

        Assert.Equal(new CurrentTenant(key, id), await CurrentTenantAsync(token));
    }

    [Fact]
    public async Task Should_TakeAccessAwayUntilActivation_When_TenantIsSuspended()
    {
        var key = NewKey();
        using var superadmin = await platform.CreateSuperadminClientAsync();
        var id = await CreateTenantAsync(superadmin, key);
        var (username, credential) = await platform.CreateMemberAsync(id);
        var session = await platform.Keycloak.LogInAsync(username, credential, Cancellation);
        // The refresh works before, so its later failure comes from the suspension.
        var refreshed = await platform.Keycloak.RefreshAsync(session.RefreshToken, Cancellation);
        Assert.NotNull(refreshed);

        await PostActionAsync(superadmin, id, "suspend");

        Assert.Null(await platform.Keycloak.RefreshAsync(refreshed.RefreshToken, Cancellation));
        var suspended = await platform.Keycloak.GetUserTokenAsync(username, credential, Cancellation);
        Assert.Null(await CurrentTenantAsync(suspended));

        await PostActionAsync(superadmin, id, "activate");

        var activated = await platform.Keycloak.GetUserTokenAsync(username, credential, Cancellation);
        Assert.Equal(new CurrentTenant(key, id), await CurrentTenantAsync(activated));
    }

    [Fact]
    public async Task Should_AdoptTheOrganization_When_ItExistsWithoutATenant()
    {
        var key = NewKey();
        var organizationId = await platform.CreateOrganizationAsync(key);
        using var superadmin = await platform.CreateSuperadminClientAsync();

        var id = await CreateTenantAsync(superadmin, key);

        Assert.Equal(organizationId, id);
    }

    private static string NewKey() => $"t{Guid.NewGuid():N}"[..20];

    private static async Task<Guid> CreateTenantAsync(HttpClient superadmin, string key)
    {
        using var response = await superadmin.PostAsJsonAsync(
            new Uri("/api/tenants", UriKind.Relative),
            new { key, name = "Acme Inc", locale = "es", timeZone = "America/La_Paz", localCurrency = "BOB" },
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        return created!["id"]!.GetValue<Guid>();
    }

    private static async Task PostActionAsync(HttpClient superadmin, Guid id, string action)
    {
        using var response = await superadmin.PostAsync(
            new Uri($"/api/tenants/{id}/{action}", UriKind.Relative),
            null,
            Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // 200 means that the host accepted the token; no tenant is the JSON null.
    private async Task<CurrentTenant?> CurrentTenantAsync(string accessToken)
    {
        using var client = platform.CreateClient(accessToken);
        using var response = await client.GetAsync(RealPlatform.CurrentTenantUri, Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<CurrentTenant?>(Cancellation);
    }
}
