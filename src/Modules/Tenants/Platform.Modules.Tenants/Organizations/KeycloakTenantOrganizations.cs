using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Platform.Modules.Tenants.Organizations;

/// <summary>
/// <see cref="ITenantOrganizations"/> over the Admin API of Keycloak. The base address of the client is the
/// realm of that API. Exceptions never quote a response body.
/// </summary>
internal sealed class KeycloakTenantOrganizations(HttpClient http) : ITenantOrganizations
{
    private const string Collection = "organizations";
    private const string EnabledField = "enabled";

    public async Task<Guid> EnsureAsync(string key, string name, CancellationToken cancellationToken)
    {
        var organization = new JsonObject { ["name"] = key, ["alias"] = key, ["description"] = name };
        using var response = await http.PostAsJsonAsync(Collection, organization, cancellationToken);

        return response.StatusCode switch
        {
            HttpStatusCode.Created => CreatedId(response),
            HttpStatusCode.Conflict => await FindIdAsync(key, cancellationToken)
                ?? throw Unexpected(response.StatusCode),
            _ => throw Unexpected(response.StatusCode),
        };
    }

    public async Task SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken)
    {
        var path = $"{Collection}/{id:D}";

        // The whole representation, because PUT replaces the object.
        var organization = await GetAsync<JsonObject>(path, cancellationToken);
        if (organization[EnabledField] is JsonValue value
            && value.TryGetValue(out bool current)
            && current == enabled)
        {
            return;
        }

        organization[EnabledField] = enabled;
        using var response = await http.PutAsJsonAsync(path, organization, cancellationToken);
        if (response.StatusCode != HttpStatusCode.NoContent)
        {
            throw Unexpected(response.StatusCode);
        }
    }

    // The search matches the name, which is the key too; the alias decides.
    private async Task<Guid?> FindIdAsync(string key, CancellationToken cancellationToken)
    {
        var path = $"{Collection}?search={Uri.EscapeDataString(key)}&exact=true";
        var found = await GetAsync<List<Organization?>>(path, cancellationToken);

        return found
            .FirstOrDefault(organization => string.Equals(organization?.Alias, key, StringComparison.Ordinal))
            ?.Id;
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        using var response = await http.GetAsync(path, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw Unexpected(response.StatusCode);
        }

        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw Unexpected(response.StatusCode);
        }
        catch (JsonException)
        {
            // Not kept as inner exception: its message can quote the body.
            throw Unexpected(response.StatusCode);
        }
    }

    // Keycloak answers with an empty body and the id at the end of Location.
    private static Guid CreatedId(HttpResponseMessage response)
    {
        var location = response.Headers.Location?.OriginalString ?? string.Empty;

        return Guid.TryParse(location[(location.LastIndexOf('/') + 1)..], out var id)
            ? id
            : throw Unexpected(response.StatusCode);
    }

    private static HttpRequestException Unexpected(HttpStatusCode status) =>
        new($"Unexpected answer of Keycloak about an organization: status {(int)status}.", null, status);

    private sealed record Organization(Guid? Id, string? Alias);
}
