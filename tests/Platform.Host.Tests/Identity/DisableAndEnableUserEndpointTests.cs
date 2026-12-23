using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Identity;

public sealed class DisableAndEnableUserEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private readonly Guid _tenantId = Guid.NewGuid();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_DisableEndSessionsAndEnableAgain_When_UserIsOfTheTenant()
    {
        var id = AddUser("cycle@acme.test", _tenantId);
        var before = api.Keycloak.Users[id].ToJsonString();
        using var client = CreateUpdaterClient();

        foreach (var repetition in (int[])[1, 2])
        {
            using var disabled = await PostAsync(client, id, "disable");
            Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
            Assert.False(IsEnabled(id));
            Assert.Equal(
                Enumerable.Repeat((string[])["update", "logout"], repetition).SelectMany(writes => writes),
                WritesOf(id));
        }

        foreach (var repetition in (int[])[1, 2])
        {
            using var enabled = await PostAsync(client, id, "enable");
            Assert.Equal(HttpStatusCode.NoContent, enabled.StatusCode);
            Assert.True(IsEnabled(id), $"Not enabled after request {repetition}.");
        }

        Assert.Equal(before, api.Keycloak.Users[id].ToJsonString());
        foreach (var change in (string[])["disabled", "enabled"])
        {
            Assert.Single(
                api.Logs.Entries,
                entry => entry.Level == LogLevel.Information
                    && entry.Text.Contains($"User {id} {change} in tenant {_tenantId}", StringComparison.Ordinal));
        }

        Assert.DoesNotContain(
            api.Logs.Entries,
            entry => entry.Text.Contains("cycle@acme.test", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Should_EndTheSessions_When_DisableIsRepeatedAfterAFailedLogout()
    {
        var id = AddUser("partial@acme.test", _tenantId);
        using var client = CreateUpdaterClient();

        api.Keycloak.FailingLogouts = true;
        try
        {
            using var failed = await PostAsync(client, id, "disable");
            await AssertProblemAsync(failed, HttpStatusCode.InternalServerError, GeneralErrorCodes.Unexpected);
        }
        finally
        {
            api.Keycloak.FailingLogouts = false;
        }

        using var repeated = await PostAsync(client, id, "disable");

        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        Assert.False(IsEnabled(id));
        Assert.Equal(["update", "update", "logout"], WritesOf(id));
    }

    [Fact]
    public async Task Should_ReturnCannotDisableSelfWithoutAChange_When_CallerIsTheUser()
    {
        var id = AddUser("self@acme.test", _tenantId);
        using var client = api.CreateClientOfUser(id, _tenantId, PlatformApi.UserUpdaterRole);

        using var response = await PostAsync(client, id, "disable");

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "IDENTITY.CANNOT_DISABLE_SELF");
        Assert.True(IsEnabled(id));
        Assert.Empty(WritesOf(id));
    }

    [Fact]
    public async Task Should_StayDisabled_When_DisabledUserEnablesThemselvesWithAnOldToken()
    {
        var id = AddUser("undo@acme.test", _tenantId);
        using var self = api.CreateClientOfUser(id, _tenantId, PlatformApi.UserUpdaterRole);
        using var client = CreateUpdaterClient();
        using var disabled = await PostAsync(client, id, "disable");
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);

        using var response = await PostAsync(self, id, "enable");

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "IDENTITY.CANNOT_ENABLE_SELF");
        Assert.False(IsEnabled(id));
        Assert.Equal(["update", "logout"], WritesOf(id));
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("enable")]
    public async Task Should_ReturnNotFoundWithoutAWrite_When_UserIsNotOfTheTenant(string action)
    {
        var other = AddUser($"other-{action}@acme.test", Guid.NewGuid());
        using var client = CreateUpdaterClient();

        foreach (var id in (Guid[])[other, Guid.NewGuid()])
        {
            using var response = await PostAsync(client, id, action);

            await AssertProblemAsync(response, HttpStatusCode.NotFound, "IDENTITY.USER_NOT_FOUND");
            Assert.Empty(WritesOf(id));
        }
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("enable")]
    public async Task Should_Refuse_When_CallerHasNoPermission(string action)
    {
        var id = AddUser($"refused-{action}@acme.test", _tenantId);
        using var anonymous = api.CreateAnonymousClient();
        using var other = api.CreateTenantUserClient(_tenantId, PlatformApi.UserInviterRole);
        using var admin = api.CreatePlatformAdminClient();

        using var unauthorized = await PostAsync(anonymous, id, action);
        using var forbidden = await PostAsync(other, id, action);
        using var forbiddenAdmin = await PostAsync(admin, id, action);

        await AssertProblemAsync(unauthorized, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
        await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
        await AssertProblemAsync(forbiddenAdmin, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
        Assert.Empty(WritesOf(id));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid id, string action) =>
        client.PostAsync(new Uri($"/api/identity/users/{id}/{action}", UriKind.Relative), content: null, Cancellation);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        Assert.Equal(code, problem!["code"]!.GetValue<string>());
    }

    private Guid AddUser(string email, Guid tenantId) => api.Keycloak.AddUser(email, pending: false, tenantId);

    private bool IsEnabled(Guid id) => api.Keycloak.Users[id]["enabled"]!.GetValue<bool>();

    private IEnumerable<string> WritesOf(Guid id) =>
        api.Keycloak.UserWrites.Where(write => write.UserId == id).Select(write => write.Write);

    private HttpClient CreateUpdaterClient() => api.CreateTenantUserClient(_tenantId, PlatformApi.UserUpdaterRole);
}
