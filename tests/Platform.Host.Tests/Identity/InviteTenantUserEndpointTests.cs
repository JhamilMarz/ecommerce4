using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Identity;

public sealed class InviteTenantUserEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_AddAMemberOfTheTenantOfTheRouteAndSendTheInvitation_When_CallerIsPlatformAdmin()
    {
        var tenantId = AddTenant("first-user");
        using var client = api.CreatePlatformAdminClient();

        using var response = await PostAsync(client, tenantId, Body("First@acme.test"));

        var id = Assert.Single(api.Keycloak.UsersWith("first@acme.test"));
        await AssertCreatedAsync(response, id, invitationSent: true);
        Assert.Equal([tenantId], TenantsOf(id));
        Assert.Single(api.Keycloak.Invitations, sent => sent.UserId == id);
        Assert.DoesNotContain(
            api.Logs.Entries,
            entry => entry.Text.Contains("first@acme.test", StringComparison.OrdinalIgnoreCase)
                || entry.Text.Contains("Zoraida", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Should_ReturnNotFoundWithoutAUser_When_TenantIsUnknown()
    {
        using var client = api.CreatePlatformAdminClient();

        using var response = await PostAsync(client, Guid.NewGuid(), Body("unknown-tenant@acme.test"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "IDENTITY.TENANT_NOT_FOUND");
        Assert.Empty(api.Keycloak.UsersWith("unknown-tenant@acme.test"));
    }

    [Fact]
    public async Task Should_ReturnUnprocessableWithoutAUser_When_TenantIsSuspended()
    {
        var tenantId = AddTenant("suspended");
        api.Keycloak.Disabled[tenantId] = true;
        using var client = api.CreatePlatformAdminClient();

        using var response = await PostAsync(client, tenantId, Body("suspended-tenant@acme.test"));

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "IDENTITY.TENANT_SUSPENDED");
        Assert.Empty(api.Keycloak.UsersWith("suspended-tenant@acme.test"));
    }

    [Fact]
    public async Task Should_ReturnConflict_When_RequestIsRepeated()
    {
        var tenantId = AddTenant("repeated");
        using var client = api.CreatePlatformAdminClient();
        using var first = await PostAsync(client, tenantId, Body("repeated@acme.test"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var second = await PostAsync(client, tenantId, Body("repeated@acme.test"));

        await AssertProblemAsync(second, HttpStatusCode.Conflict, "IDENTITY.EMAIL_TAKEN");
        var id = Assert.Single(api.Keycloak.UsersWith("repeated@acme.test"));
        Assert.Single(api.Keycloak.Invitations, sent => sent.UserId == id);
    }

    [Fact]
    public async Task Should_CompleteTheSameUser_When_JoiningTheTenantFailedBefore()
    {
        const string Email = "admin-retried@acme.test";
        var tenantId = AddTenant("retried");
        using var client = api.CreatePlatformAdminClient();

        api.Keycloak.FailingJoins = true;
        try
        {
            using var failed = await PostAsync(client, tenantId, Body(Email));
            await AssertProblemAsync(failed, HttpStatusCode.InternalServerError, GeneralErrorCodes.Unexpected);
        }
        finally
        {
            api.Keycloak.FailingJoins = false;
        }

        var id = Assert.Single(api.Keycloak.UsersWith(Email));
        using var retried = await PostAsync(client, tenantId, Body(Email));

        await AssertCreatedAsync(retried, id, invitationSent: true);
        Assert.Equal([tenantId], TenantsOf(id));
    }

    [Fact]
    public async Task Should_CreateTheUserAndWarn_When_TheEmailFails()
    {
        var tenantId = AddTenant("no-mail");
        using var client = api.CreatePlatformAdminClient();

        HttpResponseMessage response;
        api.Keycloak.FailingEmails = true;
        try
        {
            response = await PostAsync(client, tenantId, Body("admin-no-mail@acme.test"));
        }
        finally
        {
            api.Keycloak.FailingEmails = false;
        }

        using (response)
        {
            var id = Assert.Single(api.Keycloak.UsersWith("admin-no-mail@acme.test"));
            await AssertCreatedAsync(response, id, invitationSent: false);
            Assert.Single(
                api.Logs.Entries,
                entry => entry.Level == LogLevel.Warning
                    && entry.Text.Contains(id.ToString(), StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Should_ReturnTheFieldCode_When_FieldIsInvalid()
    {
        var tenantId = AddTenant("invalid");
        using var client = api.CreatePlatformAdminClient();

        using var response = await PostAsync(client, tenantId, Body("invalid"));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, GeneralErrorCodes.Validation);
        var expected = new JsonObject { ["email"] = new JsonArray(ValidationErrorCodes.InvalidFormat) };
        Assert.Equal(expected.ToJsonString(), problem["errors"]!.ToJsonString());
        Assert.Empty(api.Keycloak.UsersWith("invalid"));
    }

    [Fact]
    public async Task Should_ReturnUnauthorized_When_TokenIsMissing()
    {
        var tenantId = AddTenant("anonymous");
        using var client = api.CreateAnonymousClient();

        using var response = await PostAsync(client, tenantId, Body("admin-anonymous@acme.test"));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
        Assert.Empty(api.Keycloak.UsersWith("admin-anonymous@acme.test"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Should_ReturnForbidden_When_CallerIsATenantUser(bool inviter)
    {
        var tenantId = AddTenant($"forbidden-{inviter}");
        using var client = api.CreateTenantUserClient(
            tenantId,
            inviter ? PlatformApi.UserInviterRole : PlatformApi.SettingsEditorRole);

        using var response = await PostAsync(client, tenantId, Body("tenant-user@acme.test"));

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
        Assert.Empty(api.Keycloak.UsersWith("tenant-user@acme.test"));
    }

    private static JsonObject Body(string email) => new()
    {
        ["email"] = email,
        ["firstName"] = "Zoraida",
        ["lastName"] = "Quisbert",
        ["locale"] = "es",
        ["timeZone"] = "America/La_Paz",
    };

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid tenantId, JsonObject body) =>
        client.PostAsJsonAsync(
            new Uri($"/api/identity/tenants/{tenantId}/users", UriKind.Relative),
            body,
            Cancellation);

    private static async Task AssertCreatedAsync(HttpResponseMessage response, Guid id, bool invitationSent)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/identity/users/{id}", response.Headers.Location?.OriginalString);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        var expected = new JsonObject { ["id"] = id, ["invitationSent"] = invitationSent };
        Assert.Equal(expected.ToJsonString(), body!.ToJsonString());
    }

    private static async Task<JsonObject> AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        Assert.Equal(code, problem!["code"]!.GetValue<string>());
        return problem;
    }

    private Guid AddTenant(string alias)
    {
        var id = Guid.NewGuid();
        Assert.True(api.Keycloak.Organizations.TryAdd(alias, id));
        return id;
    }

    private List<Guid> TenantsOf(Guid userId) =>
        [.. api.Keycloak.Members.Keys.Where(member => member.UserId == userId).Select(member => member.OrganizationId)];
}
