using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Modules.Identity.Users;

/// <summary>
/// <see cref="ITenantUsers"/> over the Admin API of Keycloak. The base address of the client is the realm of
/// that API. Exceptions never quote a response body.
/// </summary>
internal sealed partial class KeycloakTenantUsers(
    HttpClient http,
    IOptions<PlatformIdentityOptions> options,
    ILogger<KeycloakTenantUsers> logger) : ITenantUsers
{
    private const string Users = "users";
    private const string PendingAction = "UPDATE_PASSWORD";

    private static readonly string[] _invitationActions = [PendingAction, "VERIFY_EMAIL"];

    public async Task<bool?> IsTenantActiveAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"organizations/{tenantId:D}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var organization = (Organization)await ReadAsync(response, typeof(Organization), cancellationToken);
        return organization.Enabled ?? throw Unexpected(response.StatusCode);
    }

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
        // The brief representation, the default, omits the required actions and attributes such as the time zone.
        var query = string.Create(
            CultureInfo.InvariantCulture,
            $"briefRepresentation=false&first={first}&max={pageSize + 1}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = $"search={Uri.EscapeDataString(search)}&{query}";
        }

        using var response = await http.GetAsync($"{Members(tenantId)}?{query}", cancellationToken);
        var members = (List<Member?>)await ReadAsync(response, typeof(List<Member?>), cancellationToken);

        var users = members.Take(pageSize).Select(member => ToUser(member, response.StatusCode)).ToList();
        return new TenantUserList(users, members.Count > pageSize);
    }

    public async Task<Guid?> AddAsync(Guid tenantId, NewTenantUser user, CancellationToken cancellationToken)
    {
        var representation = Representation(user);
        using var response = await http.PostAsJsonAsync(Users, representation, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            var createdId = CreatedId(response);
            return await JoinAsync(tenantId, createdId, replacement: null) ? createdId : null;
        }

        if (response.StatusCode != HttpStatusCode.Conflict)
        {
            throw Unexpected(response.StatusCode);
        }

        // The failed invitation may be of another tenant, with other names: they are replaced.
        return await FindAbandonedAsync(user.Email, cancellationToken) is { } id
            && await JoinAsync(tenantId, id, representation)
                ? id
                : null;
    }

    public async Task SendInvitationAsync(Guid userId, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var lifespan = (int)settings.InvitationLifetime.TotalSeconds;
        var path = string.Create(
            CultureInfo.InvariantCulture,
            $"{Users}/{userId:D}/execute-actions-email?client_id={Uri.EscapeDataString(settings.InvitationClientId!)}&redirect_uri={Uri.EscapeDataString(settings.InvitationRedirectUri!)}&lifespan={lifespan}");

        using var response = await http.PutAsJsonAsync(path, _invitationActions, cancellationToken);
        Require(response, HttpStatusCode.NoContent);
    }

    // Keycloak replaces the attributes as a whole and clears an email that does not come with them, so both are
    // read first. Nothing else is sent: an old "enabled" would undo a parallel disable.
    public async Task UpdateAsync(Guid userId, TenantUserProfile profile, CancellationToken cancellationToken)
    {
        var path = $"{Users}/{userId:D}";
        using var read = await http.GetAsync(path, cancellationToken);
        var current = (JsonObject)await ReadAsync(read, typeof(JsonObject), cancellationToken);

        // Without the email the update would destroy data.
        if (current["email"] is not { } email)
        {
            throw Unexpected(read.StatusCode);
        }

        var attributes = current["attributes"]?.DeepClone() as JsonObject ?? [];
        attributes["locale"] = new JsonArray(profile.Locale);
        attributes["zoneinfo"] = new JsonArray(profile.TimeZone);

        var update = new JsonObject
        {
            ["username"] = current["username"]?.DeepClone(),
            ["email"] = email.DeepClone(),
            ["firstName"] = profile.FirstName,
            ["lastName"] = profile.LastName,
            ["attributes"] = attributes,
        };
        using var response = await http.PutAsJsonAsync(path, update, cancellationToken);
        Require(response, HttpStatusCode.NoContent);
    }

    // Only this field: Keycloak keeps the others.
    public async Task SetEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken)
    {
        using var response = await http.PutAsJsonAsync(
            $"{Users}/{userId:D}",
            new JsonObject { ["enabled"] = enabled },
            cancellationToken);
        Require(response, HttpStatusCode.NoContent);
    }

    public async Task EndSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsync($"{Users}/{userId:D}/logout", content: null, cancellationToken);
        Require(response, HttpStatusCode.NoContent);
    }

    private static string Members(Guid tenantId) => $"organizations/{tenantId:D}/members";

    private static JsonObject Representation(NewTenantUser user) => new()
    {
        ["username"] = user.Email,
        ["email"] = user.Email,
        ["emailVerified"] = false,
        ["enabled"] = true,
        ["firstName"] = user.FirstName,
        ["lastName"] = user.LastName,
        ["requiredActions"] = new JsonArray([.. _invitationActions]),
        ["attributes"] = new JsonObject
        {
            ["locale"] = new JsonArray(user.Locale),
            ["zoneinfo"] = new JsonArray(user.TimeZone),
        },
    };

    // Keycloak answers with an empty body and the id at the end of Location.
    private static Guid CreatedId(HttpResponseMessage response)
    {
        var location = response.Headers.Location?.OriginalString ?? string.Empty;

        return Guid.TryParse(location[(location.LastIndexOf('/') + 1)..], out var id)
            ? id
            : throw Unexpected(response.StatusCode);
    }

    private static void Require(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
        {
            throw Unexpected(response.StatusCode);
        }
    }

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

    /// <summary>The user that a failed invitation left: exactly this email, still pending and without a tenant.</summary>
    private async Task<Guid?> FindAbandonedAsync(string email, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(
            $"{Users}?email={Uri.EscapeDataString(email)}&exact=true",
            cancellationToken);
        var found = (List<Member?>)await ReadAsync(response, typeof(List<Member?>), cancellationToken);

        // Keycloak stores emails in lower case. None: the email is the username of a user with another email.
        var user = found
            .Select(member => ToUser(member, response.StatusCode))
            .FirstOrDefault(user => string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase));

        return user is { Pending: true, Enabled: true }
            && await CountTenantsAsync(user.Id, cancellationToken) == 0
                ? user.Id
                : null;
    }

    /// <summary>
    /// Adds the user to the tenant and then replaces its data, if asked. False when a parallel invitation of the
    /// same email got the user first: Keycloak lets a user join two organizations, the platform does not.
    /// </summary>
    /// <remarks>
    /// Any failure takes the user out of the tenant again, so the same invitation can be repeated. There is no
    /// cancellation, because an aborted request must not leave the user half added; each call still has the timeout
    /// of the client.
    /// </remarks>
    private async Task<bool> JoinAsync(Guid tenantId, Guid userId, JsonObject? replacement)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(
                Members(tenantId),
                userId.ToString("D"),
                CancellationToken.None);
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                // Already a member: the parallel invitation is of this tenant.
                return false;
            }

            Require(response, HttpStatusCode.Created);

            // Checked after joining, so the last one to join always sees the other. When both do, both leave and
            // the user can be invited again.
            if (await CountTenantsAsync(userId, CancellationToken.None) == 1)
            {
                // Only now the user is of this tenant and may change.
                if (replacement is not null)
                {
                    await ReplaceAsync(userId, replacement);
                }

                return true;
            }
        }
        catch
        {
            // Also when the join itself failed: without an answer, Keycloak may have done it.
            await LeaveAsync(tenantId, userId);
            throw;
        }

        await LeaveAsync(tenantId, userId);
        return false;
    }

    // The whole representation: Keycloak clears the email when attributes come without it.
    private async Task ReplaceAsync(Guid userId, JsonObject representation)
    {
        using var response = await http.PutAsJsonAsync(
            $"{Users}/{userId:D}",
            representation,
            CancellationToken.None);
        Require(response, HttpStatusCode.NoContent);
    }

    private async Task LeaveAsync(Guid tenantId, Guid userId)
    {
        try
        {
            using var response = await http.DeleteAsync($"{Members(tenantId)}/{userId:D}", CancellationToken.None);

            // Not found: the user is not a member.
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                Require(response, HttpStatusCode.NoContent);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            // Nothing tries again: a person has to remove the membership.
            LogStillMember(logger, userId, tenantId, (int?)(exception as HttpRequestException)?.StatusCode);
            throw;
        }
    }

    private async Task<int> CountTenantsAsync(Guid userId, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(
            $"organizations/members/{userId:D}/organizations",
            cancellationToken);
        var tenants = (List<JsonElement>)await ReadAsync(response, typeof(List<JsonElement>), cancellationToken);
        return tenants.Count;
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "User {UserId} of a failed invitation may still be a member of tenant {TenantId}, identity provider status {StatusCode}")]
    private static partial void LogStillMember(ILogger logger, Guid userId, Guid tenantId, int? statusCode);

    private sealed record Organization(bool? Enabled);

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
