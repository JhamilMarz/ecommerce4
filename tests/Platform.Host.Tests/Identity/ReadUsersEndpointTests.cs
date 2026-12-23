using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Identity;

/// <summary><c>GET /api/identity/users</c> and <c>GET /api/identity/users/{id}</c>.</summary>
public sealed class ReadUsersEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private const string Users = "/api/identity/users";
    private const string UserNotFound = "IDENTITY.USER_NOT_FOUND";

    private readonly Guid _tenantId = Guid.NewGuid();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_ReturnEveryField_When_UserIsOfTheTenant()
    {
        var id = api.Keycloak.AddUser($"{_tenantId}@acme.test", pending: true, _tenantId);
        api.Keycloak.Users[id]["attributes"] = new JsonObject
        {
            ["locale"] = new JsonArray("es"),
            ["zoneinfo"] = new JsonArray("America/La_Paz"),
        };
        using var client = CreateReaderClient(_tenantId);

        var body = await GetOkAsync(client, $"{Users}/{id}");

        var expected = new JsonObject
        {
            ["id"] = id,
            ["email"] = $"{_tenantId}@acme.test",
            ["firstName"] = "Existing",
            ["lastName"] = "Person",
            ["locale"] = "es",
            ["timeZone"] = "America/La_Paz",
            ["enabled"] = true,
            ["pending"] = true,
            ["createdAt"] = "2023-11-14T22:13:20+00:00",
        };
        Assert.True(JsonNode.DeepEquals(expected, body), body.ToJsonString());
    }

    [Fact]
    public async Task Should_ReturnTheSameNotFound_When_IdIsUnknownOrOfAnotherTenant()
    {
        var other = api.Keycloak.AddUser($"{_tenantId}@other.test", pending: false, Guid.NewGuid());
        using var client = CreateReaderClient(_tenantId);

        var unknown = await GetProblemAsync(client, $"{Users}/{Guid.NewGuid()}", HttpStatusCode.NotFound, UserNotFound);
        var foreign = await GetProblemAsync(client, $"{Users}/{other}", HttpStatusCode.NotFound, UserNotFound);

        // Only the request itself may differ.
        foreach (var problem in (JsonObject[])[unknown, foreign])
        {
            problem.Remove("traceId");
            problem.Remove("instance");
        }

        Assert.Equal(unknown.ToJsonString(), foreign.ToJsonString());
    }

    [Fact]
    public async Task Should_ListOnlyTheUsersOfTheCallersTenant_When_ThereAreTwoTenants()
    {
        var otherTenantId = Guid.NewGuid();
        var own = api.Keycloak.AddUser($"a-{_tenantId}@acme.test", pending: false, _tenantId);
        var other = api.Keycloak.AddUser($"a-{otherTenantId}@acme.test", pending: false, otherTenantId);
        using var client = CreateReaderClient(_tenantId);
        using var otherClient = CreateReaderClient(otherTenantId);

        var all = await GetOkAsync(client, Users);
        var searched = await GetOkAsync(client, $"{Users}?search=EXISTING");
        var otherAll = await GetOkAsync(otherClient, Users);

        Assert.Equal([own], Ids(all));
        Assert.Equal([own], Ids(searched));
        Assert.Equal([other], Ids(otherAll));
        Assert.Equal(["items", "page", "pageSize", "hasMore"], all.Select(property => property.Key));
        Assert.Equal((1, 20, false), Paging(all));
    }

    [Fact]
    public async Task Should_TellWhetherThereIsANextPage_When_Paging()
    {
        Guid[] ids =
        [
            .. Enumerable.Range(1, 4)
                .Select(number => api.Keycloak.AddUser($"{number}-{_tenantId}@acme.test", pending: false, _tenantId)),
        ];
        using var client = CreateReaderClient(_tenantId);

        var first = await GetOkAsync(client, $"{Users}?pageSize=2");
        var lastFull = await GetOkAsync(client, $"{Users}?page=2&pageSize=2");
        var beyond = await GetOkAsync(client, $"{Users}?page=3&pageSize=2");

        Assert.Equal(ids[..2], Ids(first));
        Assert.Equal((1, 2, true), Paging(first));
        Assert.Equal(ids[2..], Ids(lastFull));
        Assert.Equal((2, 2, false), Paging(lastFull));
        Assert.Empty(Ids(beyond));
        Assert.Equal((3, 2, false), Paging(beyond));
    }

    [Theory]
    [InlineData("page=0", "page", ValidationErrorCodes.OutOfRange)]
    [InlineData("pageSize=0", "pageSize", ValidationErrorCodes.OutOfRange)]
    [InlineData("pageSize=101", "pageSize", ValidationErrorCodes.OutOfRange)]
    [InlineData("search=a%00", "search", ValidationErrorCodes.InvalidFormat)]
    public async Task Should_ReturnTheFieldCode_When_QueryIsInvalid(string query, string field, string code)
    {
        using var client = CreateReaderClient(_tenantId);

        await AssertInvalidAsync(client, query, field, code);
    }

    [Fact]
    public async Task Should_LimitTheSearchTo200Characters()
    {
        using var client = CreateReaderClient(_tenantId);

        await GetOkAsync(client, $"{Users}?search={new string('a', 200)}");
        await AssertInvalidAsync(client, $"search={new string('a', 201)}", "search", ValidationErrorCodes.MaxLength);
    }

    [Fact]
    public async Task Should_NotLogPersonalData_When_ReadingUsers()
    {
        var id = api.Keycloak.AddUser("secret.reader@acme.test", pending: false, _tenantId);
        using var client = CreateReaderClient(_tenantId);

        // Without a search: ASP.NET Core hosting logs the query string of every request.
        await GetOkAsync(client, Users);
        await GetOkAsync(client, $"{Users}/{id}");

        Assert.DoesNotContain(
            api.Logs.Entries,
            entry => entry.Text.Contains("secret.reader", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/55555555-5555-5555-5555-555555555555")]
    public async Task Should_RefuseTheCaller_When_NotATenantUserWithThePermission(string path)
    {
        using var anonymous = api.CreateAnonymousClient();
        using var inviter = api.CreateTenantUserClient(_tenantId, PlatformApi.UserInviterRole);
        using var admin = api.CreatePlatformAdminClient();

        await GetProblemAsync(anonymous, Users + path, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
        await GetProblemAsync(inviter, Users + path, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
        await GetProblemAsync(admin, Users + path, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    private static async Task<JsonObject> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation))!;
    }

    private static async Task<JsonObject> GetProblemAsync(
        HttpClient client,
        string path,
        HttpStatusCode status,
        string code)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Cancellation);

        Assert.Equal(status, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation))!;
        Assert.Equal(code, problem["code"]!.GetValue<string>());
        return problem;
    }

    private static async Task AssertInvalidAsync(HttpClient client, string query, string field, string code)
    {
        var problem = await GetProblemAsync(
            client,
            $"{Users}?{query}",
            HttpStatusCode.BadRequest,
            GeneralErrorCodes.Validation);

        var expected = new JsonObject { [field] = new JsonArray(code) };
        Assert.Equal(expected.ToJsonString(), problem["errors"]!.ToJsonString());
    }

    private static IEnumerable<Guid> Ids(JsonObject list) =>
        list["items"]!.AsArray().Select(item => item!["id"]!.GetValue<Guid>());

    private static (int Page, int PageSize, bool HasMore) Paging(JsonObject list) => (
        list["page"]!.GetValue<int>(),
        list["pageSize"]!.GetValue<int>(),
        list["hasMore"]!.GetValue<bool>());

    private HttpClient CreateReaderClient(Guid tenantId) =>
        api.CreateTenantUserClient(tenantId, PlatformApi.UserReaderRole);
}
