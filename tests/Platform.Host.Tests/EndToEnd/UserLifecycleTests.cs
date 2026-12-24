using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Platform.Auth;

namespace Platform.Host.Tests.EndToEnd;

/// <summary>
/// User lifecycle against a real Keycloak, PostgreSQL and mailbox. Slow: the gate skips <c>Category=E2E</c>.
/// </summary>
[Trait("Category", "E2E")]
[Collection(RealPlatformGroup.Name)]
public sealed partial class UserLifecycleTests(RealPlatform platform)
{
    private const string Locale = "es";
    private const string TimeZone = "Europe/Madrid";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_EmailALinkToKeycloak_When_SuperadminInvitesTheFirstUser()
    {
        var invited = await InviteFirstUserAsync();

        Assert.True(invited.InvitationSent);
        var email = Assert.Single(await platform.Keycloak.GetEmailsAsync(invited.Email, Cancellation));
        var link = new Uri(LinkPattern().Match(email.Text).Value);
        Assert.StartsWith(
            new Uri(platform.Keycloak.BaseAddress, "realms/platform/login-actions/action-token").AbsoluteUri,
            link.AbsoluteUri,
            StringComparison.Ordinal);
        using var browser = new HttpClient();
        using var page = await browser.GetAsync(link, Cancellation);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
    }

    [Fact]
    public async Task Should_HaveTheDataOfTheInvitation_When_InvitedUserSetsACredential()
    {
        var invited = await InviteFirstUserAsync();
        var credential = await platform.AcceptInvitationAsync(invited.Id);

        var token = await platform.Keycloak.GetUserTokenAsync(invited.Email, credential, Cancellation);

        using var client = platform.CreateClient(token);
        var user = await client.GetFromJsonAsync<CurrentUserData>(RealPlatform.CurrentUserUri, Cancellation);
        Assert.Equal(
            new CurrentUserData(invited.Id, new CurrentTenant(invited.TenantKey, invited.TenantId), Locale, TimeZone),
            user);
    }

    [Fact]
    public async Task Should_TakeAccessAwayUntilEnabled_When_UserIsDisabled()
    {
        var invited = await InviteFirstUserAsync();
        var credential = await platform.AcceptInvitationAsync(invited.Id);
        using var manager = await CreateManagerClientAsync(invited.TenantId);
        var session = await platform.Keycloak.LogInAsync(invited.Email, credential, Cancellation);
        // The refresh works before, so its later failure comes from the disable.
        var refreshed = await platform.Keycloak.RefreshAsync(session.RefreshToken, Cancellation);
        Assert.NotNull(refreshed);

        await PostActionAsync(manager, invited.Id, "disable");

        Assert.Null(await platform.Keycloak.RefreshAsync(refreshed.RefreshToken, Cancellation));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => platform.Keycloak.LogInAsync(invited.Email, credential, Cancellation));
        Assert.Contains("invalid_grant", failure.Message, StringComparison.Ordinal);

        await PostActionAsync(manager, invited.Id, "enable");

        await platform.Keycloak.LogInAsync(invited.Email, credential, Cancellation);
        Assert.Null(await platform.Keycloak.RefreshAsync(refreshed.RefreshToken, Cancellation));
    }

    [Fact]
    public async Task Should_KeepTheRolesAttribute_When_UserIsUpdated()
    {
        var invited = await InviteFirstUserAsync();
        var role = Guid.NewGuid().ToString();
        await platform.SetRolesAttributeAsync(invited.Id, role);
        using var manager = await CreateManagerClientAsync(invited.TenantId);

        using var response = await manager.PutAsJsonAsync(
            new Uri($"/api/identity/users/{invited.Id}", UriKind.Relative),
            new { firstName = "Grace", lastName = "Hopper", locale = "en", timeZone = "America/Lima" },
            Cancellation);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var user = await platform.GetUserAsync(invited.Id);
        Assert.Equal("Grace", user["firstName"]!.GetValue<string>());
        Assert.Equal(invited.Email, user["email"]!.GetValue<string>());
        var attributes = user["attributes"]!.AsObject();
        Assert.Equal(role, Assert.Single(attributes["roles"]!.AsArray())!.GetValue<string>());
        Assert.Equal("America/Lima", Assert.Single(attributes["zoneinfo"]!.AsArray())!.GetValue<string>());
    }

    [Fact]
    public async Task Should_ShowTheDataOfThePendingUser_When_UsersAreRead()
    {
        var invited = await InviteFirstUserAsync();
        using var manager = await CreateManagerClientAsync(invited.TenantId);

        var list = await manager.GetFromJsonAsync<JsonObject>(
            new Uri("/api/identity/users", UriKind.Relative),
            Cancellation);
        var single = await manager.GetFromJsonAsync<JsonObject>(
            new Uri($"/api/identity/users/{invited.Id}", UriKind.Relative),
            Cancellation);

        var listed = Assert.Single(
            list!["items"]!.AsArray(),
            item => item!["id"]!.GetValue<Guid>() == invited.Id);
        AssertPendingInvitee(listed!.AsObject());
        AssertPendingInvitee(single!);
    }

    [Fact]
    public async Task Should_AdoptTheUser_When_PendingUserWithoutTenantIsInvitedAgain()
    {
        var invited = await InviteFirstUserAsync();
        // What a failed invitation leaves: the pending user, outside every organization.
        await platform.RemoveMemberAsync(invited.TenantId, invited.Id);
        using var superadmin = await platform.CreateSuperadminClientAsync();
        var (tenantId, _) = await CreateTenantAsync(superadmin);

        using var response = await InviteAsync(superadmin, tenantId, invited.Email, "Grace");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var adopted = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        Assert.Equal(invited.Id, adopted!["id"]!.GetValue<Guid>());
        using var manager = await CreateManagerClientAsync(tenantId);
        var user = await manager.GetFromJsonAsync<JsonObject>(
            new Uri($"/api/identity/users/{invited.Id}", UriKind.Relative),
            Cancellation);
        Assert.Equal("Grace", user!["firstName"]!.GetValue<string>());
        Assert.True(user["pending"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Should_RefuseTheInvitation_When_EmailIsOfAUserOfAnotherTenant()
    {
        var invited = await InviteFirstUserAsync();
        using var superadmin = await platform.CreateSuperadminClientAsync();
        var (tenantId, _) = await CreateTenantAsync(superadmin);

        using var response = await InviteAsync(superadmin, tenantId, invited.Email, "Grace");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        Assert.Equal("IDENTITY.EMAIL_TAKEN", problem!["code"]!.GetValue<string>());
        var user = await platform.GetUserAsync(invited.Id);
        Assert.Equal("Ada", user["firstName"]!.GetValue<string>());
    }

    [GeneratedRegex(@"https?://[^\s<>""]+/login-actions/action-token\?[^\s<>""]+")]
    private static partial Regex LinkPattern();

    private static async Task PostActionAsync(HttpClient client, Guid userId, string action)
    {
        using var response = await client.PostAsync(
            new Uri($"/api/identity/users/{userId}/{action}", UriKind.Relative),
            null,
            Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // Another user of the tenant: nobody disables or enables themselves.
    private async Task<HttpClient> CreateManagerClientAsync(Guid tenantId)
    {
        var (username, credential) = await platform.CreateMemberAsync(tenantId);
        return platform.CreateClient(await platform.Keycloak.GetUserTokenAsync(username, credential, Cancellation));
    }

    private static void AssertPendingInvitee(JsonObject user)
    {
        Assert.Equal(Locale, user["locale"]?.GetValue<string>());
        Assert.Equal(TimeZone, user["timeZone"]?.GetValue<string>());
        Assert.True(user["pending"]!.GetValue<bool>());
    }

    private static async Task<(Guid Id, string Key)> CreateTenantAsync(HttpClient superadmin)
    {
        var key = $"t{Guid.NewGuid():N}"[..20];
        using var tenant = await superadmin.PostAsJsonAsync(
            new Uri("/api/tenants", UriKind.Relative),
            new { key, name = "Acme Inc", locale = "en", timeZone = "America/La_Paz", localCurrency = "BOB" },
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, tenant.StatusCode);
        var tenantId = (await tenant.Content.ReadFromJsonAsync<JsonObject>(Cancellation))!["id"]!.GetValue<Guid>();
        return (tenantId, key);
    }

    private static Task<HttpResponseMessage> InviteAsync(
        HttpClient superadmin,
        Guid tenantId,
        string email,
        string firstName) =>
        superadmin.PostAsJsonAsync(
            new Uri($"/api/identity/tenants/{tenantId}/users", UriKind.Relative),
            new { email, firstName, lastName = "Lovelace", locale = Locale, timeZone = TimeZone },
            Cancellation);

    private async Task<InvitedUser> InviteFirstUserAsync()
    {
        using var superadmin = await platform.CreateSuperadminClientAsync();
        var (tenantId, key) = await CreateTenantAsync(superadmin);

        var email = $"ada-{Guid.NewGuid():N}@users.test";
        using var response = await InviteAsync(superadmin, tenantId, email, "Ada");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);

        return new InvitedUser(
            user!["id"]!.GetValue<Guid>(),
            email,
            user["invitationSent"]!.GetValue<bool>(),
            tenantId,
            key);
    }

    private sealed record InvitedUser(Guid Id, string Email, bool InvitationSent, Guid TenantId, string TenantKey);
}
