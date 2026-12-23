using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Modules.Identity.Users;

namespace Platform.Modules.Identity.Tests;

public sealed class TenantUsersUpdateTests
{
    private const string Base = "http://keycloak:8080/admin/realms/platform/";
    private const string UserId = "11111111-2222-3333-4444-555555555555";
    private const string Hidden = "hidden-body-text";

    private const string Stored = """
        {"id":"11111111-2222-3333-4444-555555555555","username":"ana","email":"ana@acme.test","firstName":"Ana",
        "lastName":"Rojas","enabled":true,"requiredActions":["UPDATE_PASSWORD"],
        "attributes":{"locale":["es"],"zoneinfo":["America/La_Paz"],"roles":["a","b"]}}
        """;

    [Theory]
    [InlineData(
        Stored,
        """{"username":"ana","email":"ana@acme.test","firstName":"Eva","lastName":"Paz","attributes":{"locale":["en"],"zoneinfo":["Europe/Madrid"],"roles":["a","b"]}}""")]
    [InlineData(
        """{"username":"ana","email":"ana@acme.test"}""",
        """{"username":"ana","email":"ana@acme.test","firstName":"Eva","lastName":"Paz","attributes":{"locale":["en"],"zoneinfo":["Europe/Madrid"]}}""")]
    public async Task UpdateAsync_User_SendsTheNewValuesWithTheEmailAndTheOtherAttributes(string stored, string sent)
    {
        var stub = new Stub((HttpStatusCode.OK, stored), (HttpStatusCode.NoContent, string.Empty));

        await UpdateAsync(stub);

        Assert.Equal([("GET", $"{Base}users/{UserId}"), ("PUT", $"{Base}users/{UserId}")], stub.Calls);
        var body = JsonNode.Parse(Assert.Single(stub.Bodies));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(sent), body), body!.ToJsonString());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, Hidden)]
    [InlineData(HttpStatusCode.OK, Hidden)]
    [InlineData(HttpStatusCode.OK, """{"firstName":"hidden-body-text"}""")]
    public async Task UpdateAsync_UnexpectedRead_ThrowsWithoutAWrite(HttpStatusCode status, string body)
    {
        var stub = new Stub((status, body));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => UpdateAsync(stub));

        Assert.Equal(status, exception.StatusCode);
        Assert.DoesNotContain(Hidden, exception.ToString(), StringComparison.Ordinal);
        Assert.Single(stub.Calls);
    }

    [Fact]
    public async Task UpdateAsync_RefusedWrite_ThrowsWithTheStatus()
    {
        var stub = new Stub((HttpStatusCode.OK, Stored), (HttpStatusCode.BadRequest, Hidden));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => UpdateAsync(stub));

        Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
        Assert.DoesNotContain(Hidden, exception.ToString(), StringComparison.Ordinal);
    }

    private static Task UpdateAsync(Stub stub) =>
        stub.Users.UpdateAsync(
            Guid.Parse(UserId),
            new TenantUserProfile("Eva", "Paz", "en", "Europe/Madrid"),
            TestContext.Current.CancellationToken);

    private sealed class Stub : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _answers;

        public Stub(params (HttpStatusCode Status, string Body)[] answers)
        {
            _answers = new(answers);
            Users = new KeycloakTenantUsers(
                new HttpClient(this) { BaseAddress = new Uri(Base) },
                Options.Create(new PlatformIdentityOptions()),
                NullLogger<KeycloakTenantUsers>.Instance);
        }

        public KeycloakTenantUsers Users { get; }

        public List<(string Method, string Uri)> Calls { get; } = [];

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

            var (status, body) = _answers.Dequeue();
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }
}
