using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Tenants;

public sealed class CreateTenantEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private const string KeyTaken = "TENANT.KEY_TAKEN";

    private static readonly Uri _tenants = new("/api/tenants", UriKind.Relative);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_CreateTheTenant_When_BodyIsValid()
    {
        using var client = api.CreatePlatformAdminClient();

        using var response = await PostAsync(client, Body("valid"));

        var id = api.Keycloak.Organizations["valid"];
        await AssertCreatedAsync(response, "valid", id);
        Assert.Equal([(id, "active")], await StoredAsync("valid"));
    }

    [Fact]
    public async Task Should_ReturnConflictWithoutCallingKeycloak_When_KeyExists()
    {
        using var client = api.CreatePlatformAdminClient();
        using var first = await PostAsync(client, Body("existing"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var second = await PostAsync(client, Body("existing"));

        await AssertProblemAsync(second, HttpStatusCode.Conflict, KeyTaken);
        Assert.Single(api.Keycloak.Creations, "existing");
    }

    [Fact]
    public async Task Should_CreateOneTenant_When_RequestsWithTheSameKeyAreParallel()
    {
        using var client = api.CreatePlatformAdminClient();

        // Keycloak answers only when both requests are there, so both passed the check of the key.
        var arrived = 0;
        var bothArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Keycloak.OnCreate = () =>
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                bothArrived.SetResult();
            }

            return bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        };

        HttpResponseMessage[] responses;
        try
        {
            responses = await Task.WhenAll(
                PostAsync(client, Body("parallel")),
                PostAsync(client, Body("parallel")));
        }
        finally
        {
            api.Keycloak.OnCreate = () => Task.CompletedTask;
        }

        using var created = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        using var refused = Assert.Single(responses, r => r != created);
        await AssertProblemAsync(refused, HttpStatusCode.Conflict, KeyTaken);
        Assert.Equal([(api.Keycloak.Organizations["parallel"], "active")], await StoredAsync("parallel"));
    }

    [Fact]
    public async Task Should_AdoptTheOrganization_When_TheInsertOfAnEarlierRequestFailed()
    {
        using var client = api.CreatePlatformAdminClient();
        await ExecuteAsync("ALTER TABLE tenants.tenants ADD CONSTRAINT refuse_adopted CHECK (key <> 'adopted')");

        using var failed = await PostAsync(client, Body("adopted"));

        await AssertProblemAsync(failed, HttpStatusCode.InternalServerError, GeneralErrorCodes.Unexpected);
        var id = api.Keycloak.Organizations["adopted"];
        Assert.Empty(await StoredAsync("adopted"));

        await ExecuteAsync("ALTER TABLE tenants.tenants DROP CONSTRAINT refuse_adopted");
        using var retried = await PostAsync(client, Body("adopted"));

        await AssertCreatedAsync(retried, "adopted", id);
        Assert.Equal([(id, "active")], await StoredAsync("adopted"));
    }

    /// <summary>Field, its value (null: the field is missing) and the expected code.</summary>
    public static TheoryData<string, string?, string> InvalidFields => new()
    {
        { "key", null, ValidationErrorCodes.Required },
        { "key", "", ValidationErrorCodes.Required },
        { "key", "ab", ValidationErrorCodes.InvalidFormat },
        { "key", "Acme", ValidationErrorCodes.InvalidFormat },
        { "key", new string('a', 31), ValidationErrorCodes.InvalidFormat },
        { "name", null, ValidationErrorCodes.Required },
        { "name", "   ", ValidationErrorCodes.Required },
        { "name", new string('a', 201), ValidationErrorCodes.MaxLength },
        { "name", "Ac\0me", ValidationErrorCodes.InvalidFormat },
        { "name", "Ac\nme", ValidationErrorCodes.InvalidFormat },
        { "name", "<Acme", ValidationErrorCodes.InvalidFormat },
        { "name", "Acme>", ValidationErrorCodes.InvalidFormat },
        { "name", "Acme & Co", ValidationErrorCodes.InvalidFormat },
        { "locale", null, ValidationErrorCodes.Required },
        { "locale", "fr", ValidationErrorCodes.Invalid },
        { "timeZone", null, ValidationErrorCodes.Required },
        { "timeZone", "America/Nowhere", ValidationErrorCodes.Invalid },
        { "localCurrency", null, ValidationErrorCodes.Required },
        { "localCurrency", "bob", ValidationErrorCodes.InvalidFormat },
        { "localCurrency", "BO", ValidationErrorCodes.InvalidFormat },
        { "referenceCurrency", "", ValidationErrorCodes.InvalidFormat },
        { "referenceCurrency", "US1", ValidationErrorCodes.InvalidFormat },
    };

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task Should_ReturnTheFieldCode_When_FieldIsInvalid(string field, string? value, string code)
    {
        using var client = api.CreatePlatformAdminClient();
        var body = Body("invalid");
        body.Remove(field);
        if (value is not null)
        {
            body[field] = value;
        }

        using var response = await PostAsync(client, body);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, GeneralErrorCodes.Validation);
        var expected = new JsonObject { [field] = new JsonArray(code) };
        Assert.Equal(expected.ToJsonString(), problem["errors"]!.ToJsonString());
        Assert.DoesNotContain("invalid", api.Keycloak.Creations);
    }

    [Fact]
    public async Task Should_ReturnUnauthorized_When_TokenIsMissing()
    {
        using var client = api.CreateAnonymousClient();

        using var response = await PostAsync(client, Body("anonymous"));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
    }

    [Fact]
    public async Task Should_ReturnForbidden_When_UserBelongsToATenant()
    {
        using var client = api.CreateTenantUserClient();

        using var response = await PostAsync(client, Body("forbidden"));

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    private static JsonObject Body(string key) => new()
    {
        ["key"] = key,
        ["name"] = "Acme Inc",
        ["locale"] = "es",
        ["timeZone"] = "America/La_Paz",
        ["localCurrency"] = "BOB",
    };

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, JsonObject body) =>
        client.PostAsJsonAsync(_tenants, body, Cancellation);

    private static async Task AssertCreatedAsync(HttpResponseMessage response, string key, Guid id)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/tenants/{id}", response.Headers.Location?.OriginalString);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        Assert.Equal(new JsonObject { ["id"] = id, ["key"] = key }.ToJsonString(), body!.ToJsonString());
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

    private async Task<List<(Guid Id, string Status)>> StoredAsync(string key)
    {
        await using var command = api.Database.CreateCommand("SELECT id, status FROM tenants.tenants WHERE key = $1");
        command.Parameters.AddWithValue(key);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var rows = new List<(Guid Id, string Status)>();
        while (await reader.ReadAsync(Cancellation))
        {
            rows.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return rows;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = api.Database.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
