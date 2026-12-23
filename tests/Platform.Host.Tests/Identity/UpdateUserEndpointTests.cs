using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Identity;

public sealed class UpdateUserEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private const string UserNotFound = "IDENTITY.USER_NOT_FOUND";

    private readonly Guid _tenantId = Guid.NewGuid();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_ChangeTheValuesAndKeepTheRest_When_BodyIsValid()
    {
        var id = AddUser("changed@acme.test", _tenantId);
        var expected = (JsonObject)api.Keycloak.Users[id].DeepClone();
        expected["firstName"] = "Zoraida";
        expected["lastName"] = "Quisbert Ñáñez";
        expected["attributes"]!["locale"] = new JsonArray("en");
        expected["attributes"]!["zoneinfo"] = new JsonArray("Europe/Madrid");
        var body = Body();
        body["email"] = "other@acme.test";
        using var client = CreateUpdaterClient();

        using var response = await PutAsync(client, id, body);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(
            JsonNode.DeepEquals(expected, api.Keycloak.Users[id]),
            api.Keycloak.Users[id].ToJsonString());
        using var reader = api.CreateTenantUserClient(_tenantId, PlatformApi.UserReaderRole);
        var read = await reader.GetFromJsonAsync<JsonObject>(UserUri(id), Cancellation);
        Assert.Equal("changed@acme.test", read!["email"]!.GetValue<string>());
        Assert.All(
            Body(),
            field => Assert.Equal(field.Value!.GetValue<string>(), read[field.Key]!.GetValue<string>()));
        var lines = api.Logs.Entries.Select(entry => entry.Text).ToList();
        Assert.Contains(lines, line => line.Contains($"User {id} updated in tenant {_tenantId}", StringComparison.Ordinal));
        Assert.All(
            (string[])["changed@", "other@", "Zoraida", "Quisbert"],
            personal => Assert.DoesNotContain(
                lines,
                line => line.Contains(personal, StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("other-tenant")]
    public async Task Should_ReturnNotFoundWithoutAWrite_When_UserIsNotOfTheTenant(string kind)
    {
        var id = kind == "unknown" ? Guid.NewGuid() : AddUser($"{kind}@acme.test", Guid.NewGuid());
        using var client = CreateUpdaterClient();

        using var response = await PutAsync(client, id, Body());

        await AssertProblemAsync(response, HttpStatusCode.NotFound, UserNotFound);
        Assert.DoesNotContain(api.Keycloak.UserWrites, write => write.UserId == id);
    }

    /// <summary>Field, its value (null: the field is missing) and the expected code.</summary>
    [Theory]
    [InlineData("firstName", null, ValidationErrorCodes.Required)]
    [InlineData("firstName", "<Ana", ValidationErrorCodes.InvalidFormat)]
    [InlineData("lastName", "   ", ValidationErrorCodes.Required)]
    [InlineData("lastName", "An\na", ValidationErrorCodes.InvalidFormat)]
    [InlineData("locale", null, ValidationErrorCodes.Required)]
    [InlineData("locale", "fr", ValidationErrorCodes.Invalid)]
    [InlineData("timeZone", null, ValidationErrorCodes.Required)]
    [InlineData("timeZone", "America/Nowhere", ValidationErrorCodes.Invalid)]
    public async Task Should_ReturnTheFieldCode_When_FieldIsInvalid(string field, string? value, string code)
    {
        var id = AddUser($"{Guid.NewGuid():N}@acme.test", _tenantId);
        var body = Body();
        body.Remove(field);
        if (value is not null)
        {
            body[field] = value;
        }

        using var client = CreateUpdaterClient();

        using var response = await PutAsync(client, id, body);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, GeneralErrorCodes.Validation);
        var expected = new JsonObject { [field] = new JsonArray(code) };
        Assert.Equal(expected.ToJsonString(), problem["errors"]!.ToJsonString());
        Assert.DoesNotContain(api.Keycloak.UserWrites, write => write.UserId == id);
    }

    [Theory]
    [InlineData("anonymous", HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized)]
    [InlineData("other-permission", HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden)]
    [InlineData("platform-admin", HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden)]
    public async Task Should_Refuse_When_CallerMayNotUpdate(string caller, HttpStatusCode status, string code)
    {
        var id = AddUser($"{caller}@acme.test", _tenantId);
        using var client = caller switch
        {
            "anonymous" => api.CreateAnonymousClient(),
            "platform-admin" => api.CreatePlatformAdminClient(),
            _ => api.CreateTenantUserClient(_tenantId, PlatformApi.UserReaderRole),
        };

        using var response = await PutAsync(client, id, Body());

        await AssertProblemAsync(response, status, code);
        Assert.DoesNotContain(api.Keycloak.UserWrites, write => write.UserId == id);
    }

    private static JsonObject Body() => new()
    {
        ["firstName"] = "Zoraida",
        ["lastName"] = "Quisbert Ñáñez",
        ["locale"] = "en",
        ["timeZone"] = "Europe/Madrid",
    };

    private static Uri UserUri(Guid id) => new($"/api/identity/users/{id}", UriKind.Relative);

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid id, JsonObject body) =>
        client.PutAsJsonAsync(UserUri(id), body, Cancellation);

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

    private Guid AddUser(string email, Guid tenantId)
    {
        var id = api.Keycloak.AddUser(email, pending: false, tenantId);
        var user = (JsonObject)api.Keycloak.Users[id].DeepClone();
        user["attributes"] = new JsonObject
        {
            ["locale"] = new JsonArray("es"),
            ["zoneinfo"] = new JsonArray("America/La_Paz"),
            ["roles"] = new JsonArray(Guid.NewGuid().ToString(), Guid.NewGuid().ToString()),
            ["other"] = new JsonArray("kept"),
        };
        api.Keycloak.Users[id] = user;
        return id;
    }

    private HttpClient CreateUpdaterClient() => api.CreateTenantUserClient(_tenantId, PlatformApi.UserUpdaterRole);
}
