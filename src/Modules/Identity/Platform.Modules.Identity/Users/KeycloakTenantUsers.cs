using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Platform.Modules.Identity.Users;

/// <summary>
/// <see cref="ITenantUsers"/> over the Admin API of Keycloak. The base address of the client is the realm of
/// that API. Exceptions never quote a response body.
/// </summary>
internal sealed class KeycloakTenantUsers(HttpClient http) : ITenantUsers
{
    private const string PendingAction = "UPDATE_PASSWORD";

    public async Task<TenantUser?> FindAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"{Members(tenantId)}/{userId:D}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var member = (Member)await ReadAsync(response, typeof(Member), cancellationToken);
        return ToUser(member, response.StatusCode);
    }

    public async Task<TenantUserList> ListAsync(
        Guid tenantId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfEqual(pageSize, int.MaxValue);

        // Keycloak takes a 32-bit offset; no tenant has users beyond it.
        var first = (page - 1L) * pageSize;
        if (first > int.MaxValue)
        {
            return new TenantUserList([], HasMore: false);
        }

        // One user more than the page tells whether there is a next one.
        var query = string.Create(CultureInfo.InvariantCulture, $"first={first}&max={pageSize + 1}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = $"search={Uri.EscapeDataString(search)}&{query}";
        }

        using var response = await http.GetAsync($"{Members(tenantId)}?{query}", cancellationToken);
        var members = (List<Member?>)await ReadAsync(response, typeof(List<Member?>), cancellationToken);

        var users = members.Take(pageSize).Select(member => ToUser(member, response.StatusCode)).ToList();
        return new TenantUserList(users, members.Count > pageSize);
    }

    private static string Members(Guid tenantId) => $"organizations/{tenantId:D}/members";

    // Not generic: ArchUnitNET takes the type parameter of a generic async helper for the one of another
    // module's helper and reports a dependency between the modules.
    private static async Task<object> ReadAsync(
        HttpResponseMessage response,
        Type type,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw Unexpected(response.StatusCode);
        }

        try
        {
            return await response.Content.ReadFromJsonAsync(type, cancellationToken)
                ?? throw Unexpected(response.StatusCode);
        }
        catch (JsonException)
        {
            // Not kept as inner exception: its message can quote the body.
            throw Unexpected(response.StatusCode);
        }
    }

    private static TenantUser ToUser(Member? member, HttpStatusCode status)
    {
        if (member is not { Id: { } id, Enabled: { } enabled, CreatedTimestamp: { } created })
        {
            throw Unexpected(status);
        }

        return new TenantUser(
            id,
            member.Email,
            member.FirstName,
            member.LastName,
            Attribute(member, "locale"),
            Attribute(member, "zoneinfo"),
            enabled,
            member.RequiredActions?.Contains(PendingAction, StringComparer.Ordinal) == true,
            DateTimeOffset.FromUnixTimeMilliseconds(created));
    }

    private static string? Attribute(Member member, string name) =>
        member.Attributes?.GetValueOrDefault(name) is [var value, ..] ? value : null;

    private static HttpRequestException Unexpected(HttpStatusCode status) =>
        new($"Unexpected answer of Keycloak about a user: status {(int)status}.", null, status);

    private sealed record Member(
        Guid? Id,
        string? Email,
        string? FirstName,
        string? LastName,
        bool? Enabled,
        long? CreatedTimestamp,
        List<string>? RequiredActions,
        Dictionary<string, List<string?>?>? Attributes);
}
