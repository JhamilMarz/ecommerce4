using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Modules.Identity.Users;

namespace Platform.Modules.Identity.Tests;

public sealed class TenantUsersTests
{
    private const string Base = "http://keycloak:8080/admin/realms/platform/";
    private const string TenantId = "6f1f5c1e-6a53-4a0b-9d0c-2a3f4b5c6d7e";
    private const string UserId = "11111111-2222-3333-4444-555555555555";
    private const string Members = $"{Base}organizations/{TenantId}/members";
    private const string Hidden = "hidden-body-text";

    private const string Full = $$"""
        {"id":"{{UserId}}","username":"ana@acme.test","email":"ana@acme.test","firstName":"Ana","lastName":"Rojas",
        "enabled":true,"createdTimestamp":1700000000123,"requiredActions":["VERIFY_EMAIL","UPDATE_PASSWORD"],
        "attributes":{"locale":["es"],"zoneinfo":["America/La_Paz"]},"membershipType":"MANAGED"}
        """;

    private const string Minimal = $$"""{"id":"{{UserId}}","enabled":false,"createdTimestamp":0}""";

    private static readonly TenantUser _full = new(
        Guid.Parse(UserId),
        "ana@acme.test",
        "Ana",
        "Rojas",
        "es",
        "America/La_Paz",
        Enabled: true,
        Pending: true,
        DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_123));

    private static readonly TenantUser _minimal = new(
        Guid.Parse(UserId),
        null,
        null,
        null,
        null,
        null,
        Enabled: false,
        Pending: false,
        DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FindAsync_Member_ReturnsTheUser(bool full)
    {
        var stub = new Stub(HttpStatusCode.OK, full ? Full : Minimal);

        var user = await FindAsync(stub);

        Assert.Equal(full ? _full : _minimal, user);
        Assert.Equal(("GET", $"{Members}/{UserId}"), Assert.Single(stub.Calls));
    }

    [Fact]
    public async Task FindAsync_NotFound_ReturnsNull()
    {
        var stub = new Stub(HttpStatusCode.NotFound, Hidden);

        Assert.Null(await FindAsync(stub));
        Assert.Equal(("GET", $"{Members}/{UserId}"), Assert.Single(stub.Calls));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, Hidden)]
    [InlineData(HttpStatusCode.InternalServerError, Hidden)]
    [InlineData(HttpStatusCode.NoContent, "")]
    [InlineData(HttpStatusCode.OK, Hidden)]
    [InlineData(HttpStatusCode.OK, "null")]
    [InlineData(HttpStatusCode.OK, "[]")]
    [InlineData(HttpStatusCode.OK, """{"enabled":true,"createdTimestamp":0,"email":"hidden-body-text"}""")]
    public async Task FindAsync_UnexpectedAnswer_ThrowsWithTheStatus(HttpStatusCode status, string body)
    {
        var stub = new Stub(status, body);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => FindAsync(stub));

        AssertFailure(exception, status);
    }

    [Theory]
    [InlineData(null, 1, 20, "briefRepresentation=false&first=0&max=21")]
    [InlineData(" ", 3, 20, "briefRepresentation=false&first=40&max=21")]
    [InlineData("ana", 1, 1, "search=ana&briefRepresentation=false&first=0&max=2")]
    [InlineData("a b&max=9#+/?%", 2, 10, "search=a%20b%26max%3D9%23%2B%2F%3F%25&briefRepresentation=false&first=10&max=11")]
    [InlineData("ñ", 1, 100, "search=%C3%B1&briefRepresentation=false&first=0&max=101")]
    [InlineData(null, int.MaxValue, 1, "briefRepresentation=false&first=2147483646&max=2")]
    public async Task ListAsync_Arguments_SendsTheEscapedQuery(string? search, int page, int pageSize, string query)
    {
        var stub = new Stub(HttpStatusCode.OK, "[]");

        var list = await ListAsync(stub, search, page, pageSize);

        Assert.Empty(list.Items);
        Assert.False(list.HasMore);
        Assert.Equal(("GET", $"{Members}?{query}"), Assert.Single(stub.Calls));
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(2, 2, false)]
    [InlineData(3, 2, true)]
    public async Task ListAsync_Members_ReturnsThePageAndWhetherThereIsMore(int found, int returned, bool hasMore)
    {
        var stub = new Stub(HttpStatusCode.OK, $"[{string.Join(',', Enumerable.Repeat(Full, found))}]");

        var list = await ListAsync(stub, search: null, page: 1, pageSize: 2);

        Assert.Equal(Enumerable.Repeat(_full, returned), list.Items);
        Assert.Equal(hasMore, list.HasMore);
    }

    [Fact]
    public async Task ListAsync_OffsetBeyondKeycloak_ReturnsNothingWithoutACall()
    {
        var stub = new Stub(HttpStatusCode.OK, "[]");

        var list = await ListAsync(stub, search: null, page: int.MaxValue, pageSize: 100);

        Assert.Empty(list.Items);
        Assert.False(list.HasMore);
        Assert.Empty(stub.Calls);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    [InlineData(1, int.MaxValue)]
    public async Task ListAsync_InvalidPaging_Throws(int page, int pageSize)
    {
        var stub = new Stub(HttpStatusCode.OK, "[]");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ListAsync(stub, null, page, pageSize));
        Assert.Empty(stub.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, Hidden)]
    [InlineData(HttpStatusCode.Forbidden, Hidden)]
    [InlineData(HttpStatusCode.OK, Hidden)]
    [InlineData(HttpStatusCode.OK, "null")]
    [InlineData(HttpStatusCode.OK, "[null]")]
    public async Task ListAsync_UnexpectedAnswer_ThrowsWithTheStatus(HttpStatusCode status, string body)
    {
        var stub = new Stub(status, body);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => ListAsync(stub, null, 1, 20));

        AssertFailure(exception, status);
    }

    [Theory]
    [InlineData(true, """{"enabled":true}""")]
    [InlineData(false, """{"enabled":false}""")]
    public async Task SetEnabledAsync_User_SendsOnlyThatField(bool enabled, string body)
    {
        var stub = new Stub(HttpStatusCode.NoContent, string.Empty);

        await stub.Users.SetEnabledAsync(Guid.Parse(UserId), enabled, TestContext.Current.CancellationToken);

        Assert.Equal(("PUT", $"{Base}users/{UserId}"), Assert.Single(stub.Calls));
        Assert.Equal(body, Assert.Single(stub.Bodies));
    }

    [Fact]
    public async Task EndSessionsAsync_User_LogsTheUserOut()
    {
        var stub = new Stub(HttpStatusCode.NoContent, string.Empty);

        await stub.Users.EndSessionsAsync(Guid.Parse(UserId), TestContext.Current.CancellationToken);

        Assert.Equal(("POST", $"{Base}users/{UserId}/logout"), Assert.Single(stub.Calls));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changes_UnexpectedAnswer_ThrowWithTheStatus(bool sessions)
    {
        var stub = new Stub(HttpStatusCode.Forbidden, Hidden);
        var id = Guid.Parse(UserId);
        var cancellation = TestContext.Current.CancellationToken;

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => sessions
            ? stub.Users.EndSessionsAsync(id, cancellation)
            : stub.Users.SetEnabledAsync(id, enabled: false, cancellation));

        AssertFailure(exception, HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"enabled":true}""", true)]
    [InlineData(HttpStatusCode.OK, """{"enabled":false}""", false)]
    [InlineData(HttpStatusCode.NotFound, Hidden, null)]
    public async Task IsTenantActiveAsync_Answer_ReadsTheOrganization(HttpStatusCode status, string body, bool? active)
    {
        var stub = new Stub(status, body);

        Assert.Equal(active, await IsTenantActiveAsync(stub));
        Assert.Equal(("GET", $"{Base}organizations/{TenantId}"), Assert.Single(stub.Calls));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, Hidden)]
    [InlineData(HttpStatusCode.OK, Hidden)]
    [InlineData(HttpStatusCode.OK, "{}")]
    public async Task IsTenantActiveAsync_UnexpectedAnswer_ThrowsWithTheStatus(HttpStatusCode status, string body)
    {
        var stub = new Stub(status, body);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => IsTenantActiveAsync(stub));

        AssertFailure(exception, status);
    }

    [Fact]
    public void AddServices_Module_RegistersTheUsers()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Platform:Keycloak:BaseUrl"] = "https://keycloak:8443",
                ["Platform:Keycloak:Realm"] = "platform",
                ["Platform:Keycloak:ClientId"] = "platform-provisioner",
                ["Platform:Keycloak:ClientSecret"] = "stub",
                ["Platform:Identity:InvitationClientId"] = "platform-spa",
                ["Platform:Identity:InvitationRedirectUri"] = "https://app.test/",
            })
            .Build();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment());
        new IdentityModule().AddServices(services, configuration);
        using var provider = services.BuildServiceProvider();

        Assert.IsType<KeycloakTenantUsers>(provider.GetRequiredService<ITenantUsers>());
    }

    private static Task<bool?> IsTenantActiveAsync(Stub stub) =>
        stub.Users.IsTenantActiveAsync(Guid.Parse(TenantId), TestContext.Current.CancellationToken);

    private static Task<TenantUser?> FindAsync(Stub stub) =>
        stub.Users.FindAsync(Guid.Parse(TenantId), Guid.Parse(UserId), TestContext.Current.CancellationToken);

    private static Task<TenantUserList> ListAsync(Stub stub, string? search, int page, int pageSize) =>
        stub.Users.ListAsync(Guid.Parse(TenantId), search, page, pageSize, TestContext.Current.CancellationToken);

    private static void AssertFailure(HttpRequestException exception, HttpStatusCode status)
    {
        Assert.Equal(status, exception.StatusCode);
        Assert.DoesNotContain(Hidden, exception.ToString(), StringComparison.Ordinal);
    }

    private sealed class Stub : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        public Stub(HttpStatusCode status, string body)
        {
            _status = status;
            _body = body;
            Users = new KeycloakTenantUsers(
                new HttpClient(this) { BaseAddress = new Uri(Base) },
                Options.Create(new PlatformIdentityOptions()),
                NullLogger<KeycloakTenantUsers>.Instance);
        }

        public KeycloakTenantUsers Users { get; }

        /// <summary>Requests as received, with the absolute URI.</summary>
        public List<(string Method, string Uri)> Calls { get; } = [];

        /// <summary>Bodies of the requests that have one.</summary>
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls.Add((request.Method.Method, request.RequestUri!.AbsoluteUri));
            if (request.Content is not null)
            {
                Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            }

            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json"),
            };
        }
    }
}
