using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Web;

namespace Platform.Host.Tests;

/// <summary>
/// Replaces the HTTP handler of the Keycloak clients: the token endpoint and the organizations of the Admin API, in
/// memory. Everything above the handler is the real code of the host.
/// </summary>
public sealed class FakeKeycloak : HttpMessageHandler
{
    private readonly ConcurrentQueue<string> _creations = new();

    /// <summary>Organizations by alias.</summary>
    public ConcurrentDictionary<string, Guid> Organizations { get; } = new(StringComparer.Ordinal);

    /// <summary>Alias of every request to create an organization, refused ones too.</summary>
    public IReadOnlyCollection<string> Creations => _creations;

    /// <summary>Runs before an organization is created; a test can hold the request here.</summary>
    public Func<Task> OnCreate { get; set; } = () => Task.CompletedTask;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var uri = request.RequestUri!;

        return (request.Method.Method, uri.AbsolutePath) switch
        {
            ("POST", "/realms/platform/protocol/openid-connect/token") =>
                Json(new JsonObject { ["access_token"] = "fake", ["expires_in"] = 300 }),
            ("POST", "/admin/realms/platform/organizations") => await CreateAsync(request, cancellationToken),
            ("GET", "/admin/realms/platform/organizations") => Search(uri),
            _ => new HttpResponseMessage(HttpStatusCode.NotImplemented),
        };
    }

    private static HttpResponseMessage Json(JsonNode body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private async Task<HttpResponseMessage> CreateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadFromJsonAsync<JsonObject>(cancellationToken);
        var alias = body!["alias"]!.GetValue<string>();
        _creations.Enqueue(alias);
        await OnCreate();

        var id = Guid.NewGuid();
        if (!Organizations.TryAdd(alias, id))
        {
            return new HttpResponseMessage(HttpStatusCode.Conflict);
        }

        var response = new HttpResponseMessage(HttpStatusCode.Created);
        response.Headers.Location = new Uri($"{request.RequestUri}/{id}");
        return response;
    }

    private HttpResponseMessage Search(Uri uri)
    {
        var alias = HttpUtility.ParseQueryString(uri.Query)["search"]!;

        return Json(Organizations.TryGetValue(alias, out var id)
            ? new JsonArray(new JsonObject { ["id"] = id, ["alias"] = alias })
            : new JsonArray());
    }
}
