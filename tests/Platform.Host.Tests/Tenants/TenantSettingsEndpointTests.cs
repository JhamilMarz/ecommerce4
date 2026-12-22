using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Tenants;

public sealed class TenantSettingsEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private static readonly Uri _settings = new("/api/tenants/current/settings", UriKind.Relative);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_ReturnTheNewValues_When_SettingsAreChanged()
    {
        using var client = CreateAdmin(await CreateTenantAsync("settings_changed"));
        Assert.Equal(Initial().ToJsonString(), (await GetOkAsync(client)).ToJsonString());

        using var response = await PutAsync(client, Changed());

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(Changed().ToJsonString(), (await GetOkAsync(client)).ToJsonString());
    }

    [Fact]
    public async Task Should_KeepTenantsApart_When_UserOfOneReadsAndChanges()
    {
        using var first = CreateAdmin(await CreateTenantAsync("settings_first"));
        var secondId = await CreateTenantAsync("settings_second");
        using var second = CreateAdmin(secondId);

        // A tenant in the request is ignored.
        var body = Changed();
        body["tenantId"] = secondId;
        using var response = await PutAsync(first, body);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(Changed().ToJsonString(), (await GetOkAsync(first)).ToJsonString());
        Assert.Equal(Initial().ToJsonString(), (await GetOkAsync(second)).ToJsonString());
    }

    /// <summary>Field, its value (null: the field is missing) and the expected code.</summary>
    public static TheoryData<string, string?, string> InvalidFields => new()
    {
        { "locale", null, ValidationErrorCodes.Required },
        { "locale", "fr", ValidationErrorCodes.Invalid },
        { "timeZone", null, ValidationErrorCodes.Required },
        { "timeZone", "America/Nowhere", ValidationErrorCodes.Invalid },
        { "localCurrency", null, ValidationErrorCodes.Required },
        { "localCurrency", "bob", ValidationErrorCodes.InvalidFormat },
        { "referenceCurrency", null, ValidationErrorCodes.Required },
        { "referenceCurrency", "", ValidationErrorCodes.Required },
        { "referenceCurrency", "US1", ValidationErrorCodes.InvalidFormat },
    };

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task Should_ReturnTheFieldCode_When_FieldIsInvalid(string field, string? value, string code)
    {
        using var client = CreateAdmin(Guid.NewGuid());
        var body = Changed();
        body.Remove(field);
        if (value is not null)
        {
            body[field] = value;
        }

        using var response = await PutAsync(client, body);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, GeneralErrorCodes.Validation);
        var expected = new JsonObject { [field] = new JsonArray(code) };
        Assert.Equal(expected.ToJsonString(), problem["errors"]!.ToJsonString());
    }

    [Fact]
    public async Task Should_ReturnNotFound_When_TenantOfTheTokenIsNotStored()
    {
        using var client = CreateAdmin(Guid.NewGuid());

        using var read = await client.GetAsync(_settings, Cancellation);
        using var written = await PutAsync(client, Changed());

        await AssertProblemAsync(read, HttpStatusCode.NotFound, "TENANT.NOT_FOUND");
        await AssertProblemAsync(written, HttpStatusCode.NotFound, "TENANT.NOT_FOUND");
    }

    [Fact]
    public async Task Should_ReturnForbidden_When_UserLacksThePermission()
    {
        var id = await CreateTenantAsync("settings_denied");
        using var reader = api.CreateTenantUserClient(id, PlatformApi.SettingsReaderRole);
        using var editor = api.CreateTenantUserClient(id, PlatformApi.SettingsEditorRole);

        using var written = await PutAsync(reader, Changed());
        using var read = await editor.GetAsync(_settings, Cancellation);

        await AssertProblemAsync(written, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
        await AssertProblemAsync(read, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    [Fact]
    public async Task Should_ReturnForbidden_When_UserIsPlatformAdmin()
    {
        using var client = api.CreatePlatformAdminClient();

        using var read = await client.GetAsync(_settings, Cancellation);
        using var written = await PutAsync(client, Changed());

        await AssertProblemAsync(read, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
        await AssertProblemAsync(written, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    [Fact]
    public async Task Should_ReturnUnauthorized_When_TokenIsMissing()
    {
        using var client = api.CreateAnonymousClient();

        using var read = await client.GetAsync(_settings, Cancellation);
        using var written = await PutAsync(client, Changed());

        await AssertProblemAsync(read, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
        await AssertProblemAsync(written, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
    }

    private static JsonObject Initial() => new()
    {
        ["locale"] = "es",
        ["timeZone"] = "America/La_Paz",
        ["localCurrency"] = "BOB",
        ["referenceCurrency"] = "USD",
    };

    private static JsonObject Changed() => new()
    {
        ["locale"] = "en",
        ["timeZone"] = "America/Sao_Paulo",
        ["localCurrency"] = "BRL",
        ["referenceCurrency"] = "EUR",
    };

    private HttpClient CreateAdmin(Guid tenantId) => api.CreateTenantUserClient(
        tenantId, PlatformApi.SettingsReaderRole, PlatformApi.SettingsEditorRole);

    private async Task<Guid> CreateTenantAsync(string key)
    {
        using var client = api.CreatePlatformAdminClient();
        var body = Initial();
        body["key"] = key;
        body["name"] = "Acme Inc";
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/tenants", UriKind.Relative), body, Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        return created!["id"]!.GetValue<Guid>();
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, JsonObject body) =>
        client.PutAsJsonAsync(_settings, body, Cancellation);

    private static async Task<JsonObject> GetOkAsync(HttpClient client)
    {
        using var response = await client.GetAsync(_settings, Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        return body!;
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
}
