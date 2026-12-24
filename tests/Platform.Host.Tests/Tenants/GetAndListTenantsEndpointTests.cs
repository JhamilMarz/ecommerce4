using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Tenants;

public sealed class GetAndListTenantsEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_ReturnEveryField_When_TenantExists()
    {
        using var client = api.CreatePlatformAdminClient();
        var id = await CreateAsync(client, "read_one");

        var body = await GetOkAsync(client, $"/api/tenants/{id}");

        var createdAt = body["createdAt"]!.GetValue<DateTimeOffset>();
        Assert.Equal(TimeSpan.Zero, createdAt.Offset);
        body.Remove("createdAt");
        var expected = new JsonObject
        {
            ["id"] = id,
            ["key"] = "read_one",
            ["name"] = "Acme Inc",
            ["status"] = "active",
            ["locale"] = "es",
            ["timeZone"] = "America/La_Paz",
            ["localCurrency"] = "BOB",
            ["referenceCurrency"] = "USD",
        };
        Assert.Equal(expected.ToJsonString(), body.ToJsonString());
    }

    [Fact]
    public async Task Should_ReturnNotFound_When_IdIsUnknown()
    {
        using var client = api.CreatePlatformAdminClient();

        using var response = await GetAsync(client, $"/api/tenants/{Guid.NewGuid()}");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "TENANT.NOT_FOUND");
    }

    [Fact]
    public async Task Should_ReturnAPage_When_ListIsFiltered()
    {
        using var client = api.CreatePlatformAdminClient();
        var id = await CreateAsync(client, "listed_one");
        await CreateAsync(client, "listed_two");

        var body = await GetOkAsync(client, "/api/tenants?search=LISTED_&status=active&page=1&pageSize=1");

        var item = Assert.Single(body["items"]!.AsArray())!.AsObject();
        Assert.Equal(["id", "key", "name", "status", "createdAt"], item.Select(property => property.Key));
        Assert.Equal(id, item["id"]!.GetValue<Guid>());
        Assert.Equal(
            (1, 1, 2),
            (body["page"]!.GetValue<int>(), body["pageSize"]!.GetValue<int>(), body["total"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Should_ReturnNoRow_When_SearchHoldsQuotesAndSql()
    {
        using var client = api.CreatePlatformAdminClient();
        await CreateAsync(client, "injection_probe");
        string[] searches =
        [
            "'",
            "\"",
            "injection_probe' OR '1'='1",
            "' OR 1=1 --",
            "\\' OR true --",
            "'; DROP TABLE tenants.tenants; --",
            "' UNION SELECT * FROM tenants.tenants --",
        ];

        foreach (var search in searches)
        {
            var body = await GetOkAsync(client, "/api/tenants?search=" + Uri.EscapeDataString(search));

            Assert.Empty(body["items"]!.AsArray());
            Assert.Equal(0, body["total"]!.GetValue<int>());
        }

        var after = await GetOkAsync(client, "/api/tenants?search=injection_probe");
        Assert.Equal(1, after["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task Should_UseTheDefaultPage_When_ListHasNoParameters()
    {
        using var client = api.CreatePlatformAdminClient();

        var body = await GetOkAsync(client, "/api/tenants");

        Assert.Equal((1, 20), (body["page"]!.GetValue<int>(), body["pageSize"]!.GetValue<int>()));
    }

    /// <summary>Query string, field and the expected code.</summary>
    public static TheoryData<string, string, string> InvalidParameters => new()
    {
        { "status=deleted", "status", ValidationErrorCodes.Invalid },
        { "status=Active", "status", ValidationErrorCodes.Invalid },
        { "search=" + new string('a', 201), "search", ValidationErrorCodes.MaxLength },
        { "search=%00", "search", ValidationErrorCodes.InvalidFormat },
        { "page=0", "page", ValidationErrorCodes.OutOfRange },
        { "pageSize=0", "pageSize", ValidationErrorCodes.OutOfRange },
        { "pageSize=101", "pageSize", ValidationErrorCodes.OutOfRange },
    };

    [Theory]
    [MemberData(nameof(InvalidParameters))]
    public async Task Should_ReturnTheFieldCode_When_ParameterIsInvalid(string query, string field, string code)
    {
        using var client = api.CreatePlatformAdminClient();

        using var response = await GetAsync(client, "/api/tenants?" + query);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, GeneralErrorCodes.Validation);
        var expected = new JsonObject { [field] = new JsonArray(code) };
        Assert.Equal(expected.ToJsonString(), problem["errors"]!.ToJsonString());
    }

    [Theory]
    [InlineData("/api/tenants")]
    [InlineData("/api/tenants/0b9f8f0e-0000-0000-0000-000000000001")]
    public async Task Should_ReturnUnauthorized_When_TokenIsMissing(string path)
    {
        using var client = api.CreateAnonymousClient();

        using var response = await GetAsync(client, path);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
    }

    [Theory]
    [InlineData("/api/tenants")]
    [InlineData("/api/tenants/0b9f8f0e-0000-0000-0000-000000000001")]
    public async Task Should_ReturnForbidden_When_UserBelongsToATenant(string path)
    {
        using var client = api.CreateTenantUserClient();

        using var response = await GetAsync(client, path);

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    private static async Task<Guid> CreateAsync(HttpClient client, string key)
    {
        var body = new JsonObject
        {
            ["key"] = key,
            ["name"] = "Acme Inc",
            ["locale"] = "es",
            ["timeZone"] = "America/La_Paz",
            ["localCurrency"] = "BOB",
        };
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/tenants", UriKind.Relative), body, Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        return created!["id"]!.GetValue<Guid>();
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) =>
        client.GetAsync(new Uri(path, UriKind.Relative), Cancellation);

    private static async Task<JsonObject> GetOkAsync(HttpClient client, string path)
    {
        using var response = await GetAsync(client, path);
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
