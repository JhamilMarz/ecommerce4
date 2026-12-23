using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Platform.Modules.Tenants.Organizations;

namespace Platform.Modules.Tenants.Tests;

public sealed class TenantOrganizationsTests
{
    private const string Base = "http://keycloak:8080/admin/realms/platform/";
    private const string Id = "6f1f5c1e-6a53-4a0b-9d0c-2a3f4b5c6d7e";
    private const string OtherId = "11111111-2222-3333-4444-555555555555";
    private const string Create = """{"name":"acme","alias":"acme","description":"Acme Inc"}""";
    private const string Hidden = "hidden-body-text";

    private static readonly Call _postCall = new("POST", "organizations", Create);
    private static readonly Call _searchCall = new("GET", "organizations?search=acme&exact=true", null);
    private static readonly Call _readCall = new("GET", $"organizations/{Id}", null);

    public static TheoryData<string, Answer[]> EnsureAnswers => new()
    {
        { "created", [Created($"{Base}organizations/{Id}")] },
        {
            "exists",
            [
                new(HttpStatusCode.Conflict),
                new(HttpStatusCode.OK, $$"""[{"id":"{{OtherId}}","alias":"Acme"},{"id":"{{Id}}","alias":"acme"}]"""),
            ]
        },
    };

    [Theory]
    [MemberData(nameof(EnsureAnswers))]
    public async Task EnsureAsync_NewOrExistingKey_ReturnsTheId(string scenario, Answer[] answers)
    {
        var stub = new Stub(answers);

        var id = await stub.Organizations.EnsureAsync("acme", "Acme Inc", TestContext.Current.CancellationToken);

        Assert.Equal(Guid.Parse(Id), id);
        Call[] expected = scenario == "created" ? [_postCall] : [_postCall, _searchCall];
        AssertCalls(expected, stub);
    }

    public static TheoryData<string, Answer[], HttpStatusCode> EnsureFailures => new()
    {
        { "bad request", [new(HttpStatusCode.BadRequest, Hidden)], HttpStatusCode.BadRequest },
        { "other success", [new(HttpStatusCode.OK, Hidden)], HttpStatusCode.OK },
        { "no location", [new(HttpStatusCode.Created)], HttpStatusCode.Created },
        { "location without id", [Created($"{Base}organizations/none")], HttpStatusCode.Created },
        {
            "conflict, nothing found",
            [new(HttpStatusCode.Conflict, Hidden), new(HttpStatusCode.OK, "[]")],
            HttpStatusCode.Conflict
        },
        {
            "conflict, other alias",
            [new(HttpStatusCode.Conflict), new(HttpStatusCode.OK, $$"""[{"id":"{{Id}}","alias":"acme2"}]""")],
            HttpStatusCode.Conflict
        },
        {
            "search refused",
            [new(HttpStatusCode.Conflict), new(HttpStatusCode.Forbidden, Hidden)],
            HttpStatusCode.Forbidden
        },
        { "search not JSON", [new(HttpStatusCode.Conflict), new(HttpStatusCode.OK, Hidden)], HttpStatusCode.OK },
    };

    [Theory]
    [MemberData(nameof(EnsureFailures))]
    public async Task EnsureAsync_UnexpectedAnswer_ThrowsWithTheStatus(
        string scenario,
        Answer[] answers,
        HttpStatusCode status)
    {
        var stub = new Stub(answers);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => stub.Organizations.EnsureAsync("acme", "Acme Inc", TestContext.Current.CancellationToken));

        AssertFailure(exception, status, scenario);
        AssertCalls(answers.Length == 1 ? [_postCall] : [_postCall, _searchCall], stub);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task SetEnabledAsync_OtherValue_PutsTheWholeObject(bool current, bool wanted)
    {
        var stub = new Stub(new(HttpStatusCode.OK, Representation(current)), new(HttpStatusCode.NoContent));

        await stub.Organizations.SetEnabledAsync(Guid.Parse(Id), wanted, TestContext.Current.CancellationToken);

        AssertCalls([_readCall, new("PUT", $"organizations/{Id}", Representation(wanted))], stub);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SetEnabledAsync_SameValue_SendsNoPut(bool enabled)
    {
        var stub = new Stub(new Answer(HttpStatusCode.OK, Representation(enabled)));

        await stub.Organizations.SetEnabledAsync(Guid.Parse(Id), enabled, TestContext.Current.CancellationToken);

        AssertCalls([_readCall], stub);
    }

    public static TheoryData<string, Answer[], HttpStatusCode> SetEnabledFailures => new()
    {
        { "unknown", [new(HttpStatusCode.NotFound, Hidden)], HttpStatusCode.NotFound },
        { "not an object", [new(HttpStatusCode.OK, "[]")], HttpStatusCode.OK },
        { "null", [new(HttpStatusCode.OK, "null")], HttpStatusCode.OK },
        {
            "update refused",
            [new(HttpStatusCode.OK, Representation(true)), new(HttpStatusCode.BadRequest, Hidden)],
            HttpStatusCode.BadRequest
        },
    };

    [Theory]
    [MemberData(nameof(SetEnabledFailures))]
    public async Task SetEnabledAsync_UnexpectedAnswer_ThrowsWithTheStatus(
        string scenario,
        Answer[] answers,
        HttpStatusCode status)
    {
        var stub = new Stub(answers);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => stub.Organizations.SetEnabledAsync(Guid.Parse(Id), false, TestContext.Current.CancellationToken));

        AssertFailure(exception, status, scenario);
        Assert.Equal(answers.Length, stub.Calls.Count);
    }

    [Fact]
    public void AddServices_Module_RegistersTheOrganizations()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Platform:Keycloak:BaseUrl"] = "https://keycloak:8443",
                ["Platform:Keycloak:Realm"] = "platform",
                ["Platform:Keycloak:ClientId"] = "platform-provisioner",
                ["Platform:Keycloak:ClientSecret"] = "stub",
            })
            .Build());
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment());
        new TenantsModule().AddServices(services, configuration);
        using var provider = services.BuildServiceProvider();

        Assert.IsType<KeycloakTenantOrganizations>(provider.GetRequiredService<ITenantOrganizations>());
    }

    private static string Representation(bool enabled) =>
        $$"""{"id":"{{Id}}","name":"acme","alias":"acme","enabled":{{(enabled ? "true" : "false")}},"description":"Acme Inc","attributes":{"plan":["basic"]},"domains":[{"name":"acme.test","verified":false}]}""";

    private static Answer Created(string location) => new(HttpStatusCode.Created, Location: location);

    private static void AssertFailure(HttpRequestException exception, HttpStatusCode status, string scenario)
    {
        Assert.True(status == exception.StatusCode, scenario);
        Assert.DoesNotContain(Hidden, exception.ToString(), StringComparison.Ordinal);
    }

    // Bodies are compared as JSON: the order of the fields does not matter.
    private static void AssertCalls(Call[] expected, Stub stub)
    {
        Assert.Equal(
            expected.Select(call => (call.Method, Base + call.Path)),
            stub.Calls.Select(call => (call.Method, call.Path)));
        Assert.All(
            expected.Zip(stub.Calls),
            pair => Assert.True(
                JsonNode.DeepEquals(Parse(pair.First.Body), Parse(pair.Second.Body)),
                $"Body of {pair.First.Method} {pair.First.Path}: {pair.Second.Body}"));
    }

    private static JsonNode? Parse(string? body) => body is null ? null : JsonNode.Parse(body);

    public sealed record Answer(HttpStatusCode Status, string? Body = null, string? Location = null);

    private sealed record Call(string Method, string Path, string? Body);

    private sealed class Stub : HttpMessageHandler
    {
        private readonly Queue<Answer> _answers;

        public Stub(params Answer[] answers)
        {
            _answers = new Queue<Answer>(answers);
            Organizations = new KeycloakTenantOrganizations(new HttpClient(this) { BaseAddress = new Uri(Base) });
        }

        public KeycloakTenantOrganizations Organizations { get; }

        /// <summary>Requests as received; <see cref="Call.Path"/> is the absolute URI.</summary>
        public List<Call> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls.Add(new Call(
                request.Method.Method,
                request.RequestUri!.AbsoluteUri,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));

            var answer = _answers.Dequeue();
            var response = new HttpResponseMessage(answer.Status);
            if (answer.Body is not null)
            {
                response.Content = new StringContent(answer.Body, Encoding.UTF8, "application/json");
            }

            if (answer.Location is not null)
            {
                response.Headers.Location = new Uri(answer.Location);
            }

            return response;
        }
    }
}
