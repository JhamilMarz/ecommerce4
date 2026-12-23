using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Identity;

public sealed class ResendInvitationEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private const string NotFound = "IDENTITY.USER_NOT_FOUND";

    private readonly Guid _tenantId = Guid.NewGuid();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_SendTheInvitationOfTheOptions_When_UserIsPending()
    {
        var id = api.Keycloak.AddUser("resent.person@acme.test", pending: true, _tenantId);
        using var client = CreateInviterClient();

        using var response = await PostAsync(client, id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(
            "?client_id=fake-spa&redirect_uri=https%3A%2F%2Ffake-spa.test%2F&lifespan=86400",
            Assert.Single(api.Keycloak.Invitations, sent => sent.UserId == id).Query);
        var lines = api.Logs.Entries.Select(entry => entry.Text).ToList();
        Assert.Contains(
            lines,
            line => line.Contains($"Invitation of user {id} sent again", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("resent.person", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("accepted", false, true, "IDENTITY.INVITATION_ACCEPTED")]
    [InlineData("disabled", true, false, "IDENTITY.USER_DISABLED")]
    public async Task Should_ReturnTheCodeWithoutAnEmail_When_UserCannotBeInvited(
        string name,
        bool pending,
        bool enabled,
        string code)
    {
        var id = api.Keycloak.AddUser($"{name}-resend@acme.test", pending, _tenantId);
        api.Keycloak.Users[id]["enabled"] = enabled;
        using var client = CreateInviterClient();

        using var response = await PostAsync(client, id);

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, code);
        Assert.DoesNotContain(api.Keycloak.Invitations, sent => sent.UserId == id);
    }

    [Fact]
    public async Task Should_ReturnNotFound_When_IdIsUnknown()
    {
        using var client = CreateInviterClient();

        using var response = await PostAsync(client, Guid.NewGuid());

        await AssertProblemAsync(response, HttpStatusCode.NotFound, NotFound);
    }

    [Fact]
    public async Task Should_ReturnNotFoundWithoutAnEmail_When_UserIsOfAnotherTenant()
    {
        var id = api.Keycloak.AddUser("other-resend@acme.test", pending: true, Guid.NewGuid());
        using var client = CreateInviterClient();

        using var response = await PostAsync(client, id);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, NotFound);
        Assert.DoesNotContain(api.Keycloak.Invitations, sent => sent.UserId == id);
    }

    [Fact]
    public async Task Should_FailAndKeepTheUserPending_When_TheEmailFails()
    {
        var id = api.Keycloak.AddUser("no-mail-resend@acme.test", pending: true, _tenantId);
        var before = api.Keycloak.Users[id].ToJsonString();
        using var client = CreateInviterClient();

        api.Keycloak.FailingEmails = true;
        try
        {
            using var response = await PostAsync(client, id);

            await AssertProblemAsync(response, HttpStatusCode.InternalServerError, GeneralErrorCodes.Unexpected);
        }
        finally
        {
            api.Keycloak.FailingEmails = false;
        }

        Assert.Equal(before, api.Keycloak.Users[id].ToJsonString());
    }

    [Fact]
    public async Task Should_ReturnUnauthorized_When_TokenIsMissing()
    {
        using var client = api.CreateAnonymousClient();

        await AssertRefusedAsync(client, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
    }

    [Fact]
    public async Task Should_ReturnForbidden_When_UserHasOtherPermissions()
    {
        using var client = api.CreateTenantUserClient(_tenantId, PlatformApi.UserUpdaterRole);

        await AssertRefusedAsync(client, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    [Fact]
    public async Task Should_ReturnForbidden_When_UserIsPlatformAdmin()
    {
        using var client = api.CreatePlatformAdminClient();

        await AssertRefusedAsync(client, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid id) =>
        client.PostAsync(
            new Uri($"/api/identity/users/{id}/invitation", UriKind.Relative),
            content: null,
            Cancellation);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        Assert.Equal(code, problem!["code"]!.GetValue<string>());
    }

    private async Task AssertRefusedAsync(HttpClient client, HttpStatusCode status, string code)
    {
        var id = api.Keycloak.AddUser($"{Guid.NewGuid()}@acme.test", pending: true, _tenantId);

        using var response = await PostAsync(client, id);

        await AssertProblemAsync(response, status, code);
        Assert.DoesNotContain(api.Keycloak.Invitations, sent => sent.UserId == id);
    }

    private HttpClient CreateInviterClient() => api.CreateTenantUserClient(_tenantId, PlatformApi.UserInviterRole);
}
