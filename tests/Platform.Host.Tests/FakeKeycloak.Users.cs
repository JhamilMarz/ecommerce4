using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Web;

namespace Platform.Host.Tests;

/// <summary>The users of the Admin API and their organizations. Any organization id is accepted.</summary>
public sealed partial class FakeKeycloak
{
    private const string Realm = "/admin/realms/platform/";

    private readonly ConcurrentQueue<(Guid UserId, string Query)> _invitations = new();
    private readonly ConcurrentQueue<(Guid UserId, string Write)> _userWrites = new();
    private readonly Lock _usersLock = new();

    /// <summary>Users by id, as Keycloak represents them. Never changed in place.</summary>
    public ConcurrentDictionary<Guid, JsonObject> Users { get; } = new();

    /// <summary>Memberships of the users.</summary>
    public ConcurrentDictionary<(Guid OrganizationId, Guid UserId), bool> Members { get; } = new();

    /// <summary>Emails sent, with the query of the request.</summary>
    public IReadOnlyCollection<(Guid UserId, string Query)> Invitations => _invitations;

    /// <summary>Updates of users and ends of their sessions, in order.</summary>
    public IReadOnlyCollection<(Guid UserId, string Write)> UserWrites => _userWrites;

    /// <summary>While true, no session can be ended.</summary>
    public bool FailingLogouts { get; set; }

    /// <summary>While true, no user can join an organization.</summary>
    public bool FailingJoins { get; set; }

    /// <summary>While true, no email can be sent.</summary>
    public bool FailingEmails { get; set; }

    /// <summary>Adds a user, member of these organizations.</summary>
    public Guid AddUser(string email, bool pending, params Guid[] organizationIds)
    {
        ArgumentNullException.ThrowIfNull(organizationIds);
        var id = Guid.NewGuid();
        Users[id] = new JsonObject
        {
            ["id"] = id,
            ["username"] = email,
            ["email"] = email,
            ["emailVerified"] = !pending,
            ["enabled"] = true,
            ["firstName"] = "Existing",
            ["lastName"] = "Person",
            ["createdTimestamp"] = 1_700_000_000_000,
            ["requiredActions"] = pending ? new JsonArray("VERIFY_EMAIL", "UPDATE_PASSWORD") : [],
        };
        foreach (var organizationId in organizationIds)
        {
            Members[(organizationId, id)] = true;
        }

        return id;
    }

    /// <summary>Ids of the users with this email.</summary>
    public IReadOnlyList<Guid> UsersWith(string email) =>
        [.. Users.Where(user => HasEmail(user.Value, email)).Select(user => user.Key)];

    private static bool HasEmail(JsonObject user, string? email) =>
        string.Equals(user["email"]!.GetValue<string>(), email, StringComparison.OrdinalIgnoreCase);

    /// <summary>Answers the requests about users; null for any other.</summary>
    private async Task<HttpResponseMessage?> UsersAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        if (!uri.AbsolutePath.StartsWith(Realm, StringComparison.Ordinal))
        {
            return null;
        }

        return (request.Method.Method, uri.AbsolutePath[Realm.Length..].Split('/')) switch
        {
            ("POST", ["users"]) => await CreateUserAsync(request, cancellationToken),
            ("GET", ["users"]) => SearchUsers(uri),
            ("GET", ["users", var user]) => GetUser(Guid.Parse(user)),
            ("PUT", ["users", var user]) => await UpdateUserAsync(request, Guid.Parse(user), cancellationToken),
            ("POST", ["users", var user, "logout"]) => Logout(Guid.Parse(user)),
            ("PUT", ["users", var user, "execute-actions-email"]) => SendEmail(Guid.Parse(user), uri),
            ("GET", ["organizations", "members", var user, "organizations"]) => OrganizationsOf(Guid.Parse(user)),
            ("GET", ["organizations", var organization, "members"]) => SearchMembers(Guid.Parse(organization), uri),
            ("GET", ["organizations", var organization, "members", var user]) => Member(
                Guid.Parse(organization),
                Guid.Parse(user)),
            ("POST", ["organizations", var organization, "members"]) => Join(
                Guid.Parse(organization),
                await request.Content!.ReadFromJsonAsync<Guid>(cancellationToken)),
            ("DELETE", ["organizations", var organization, "members", var user]) => new HttpResponseMessage(
                Members.TryRemove((Guid.Parse(organization), Guid.Parse(user)), out _)
                    ? HttpStatusCode.NoContent
                    : HttpStatusCode.NotFound),
            _ => null,
        };
    }

    private async Task<HttpResponseMessage> CreateUserAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var user = await ReadUserAsync(request, cancellationToken);
        var id = Guid.NewGuid();
        user["id"] = id;
        user["createdTimestamp"] = 1_700_000_000_000;
        lock (_usersLock)
        {
            if (Users.Values.Any(existing => HasEmail(existing, user["email"]!.GetValue<string>())))
            {
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            }

            Users[id] = user;
        }

        var response = new HttpResponseMessage(HttpStatusCode.Created);
        response.Headers.Location = new Uri($"{request.RequestUri}/{id}");
        return response;
    }

    private async Task<HttpResponseMessage> UpdateUserAsync(
        HttpRequestMessage request,
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!Users.TryGetValue(id, out var stored))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var updated = (JsonObject)stored.DeepClone();
        foreach (var (name, value) in await ReadUserAsync(request, cancellationToken))
        {
            updated[name] = value?.DeepClone();
        }

        _userWrites.Enqueue((id, "update"));
        Users[id] = updated;
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    private HttpResponseMessage Logout(Guid userId)
    {
        if (FailingLogouts || !Users.ContainsKey(userId))
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }

        _userWrites.Enqueue((userId, "logout"));
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    // Keycloak stores emails and usernames in lower case.
    private static async Task<JsonObject> ReadUserAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var user = (await request.Content!.ReadFromJsonAsync<JsonObject>(cancellationToken))!;
        foreach (var name in (string[])["email", "username"])
        {
            // An update may carry only some fields.
            if (user[name] is { } value)
            {
#pragma warning disable CA1308 // The behavior of Keycloak.
                user[name] = value.GetValue<string>().ToLowerInvariant();
#pragma warning restore CA1308
            }
        }

        return user;
    }

    private HttpResponseMessage SearchUsers(Uri uri)
    {
        var email = HttpUtility.ParseQueryString(uri.Query)["email"];

        return Json(new JsonArray(
            [.. Users.Values.Where(user => HasEmail(user, email)).Select(user => user.DeepClone())]));
    }

    private HttpResponseMessage GetUser(Guid userId) =>
        Users.TryGetValue(userId, out var user)
            ? Json(user.DeepClone())
            : new HttpResponseMessage(HttpStatusCode.NotFound);

    private HttpResponseMessage Member(Guid organizationId, Guid userId) =>
        Members.ContainsKey((organizationId, userId))
            ? Json(Users[userId].DeepClone())
            : new HttpResponseMessage(HttpStatusCode.NotFound);

    // Ordered by username; the search is a part of the username, email or names.
    private HttpResponseMessage SearchMembers(Guid organizationId, Uri uri)
    {
        var query = HttpUtility.ParseQueryString(uri.Query);
        var search = query["search"] ?? string.Empty;
        var found = Members.Keys
            .Where(member => member.OrganizationId == organizationId)
            .Select(member => Users[member.UserId])
            .Where(user => ((string[])["username", "email", "firstName", "lastName"]).Any(
                name => user[name]!.GetValue<string>().Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(user => user["username"]!.GetValue<string>(), StringComparer.Ordinal)
            .Skip(int.Parse(query["first"]!, CultureInfo.InvariantCulture))
            .Take(int.Parse(query["max"]!, CultureInfo.InvariantCulture));

        return Json(new JsonArray([.. found.Select(user => user.DeepClone())]));
    }

    private HttpResponseMessage SendEmail(Guid userId, Uri uri)
    {
        if (FailingEmails || !Users.ContainsKey(userId))
        {
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        }

        _invitations.Enqueue((userId, uri.Query));
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    private HttpResponseMessage OrganizationsOf(Guid userId) => Json(new JsonArray(
        [.. Members.Keys
            .Where(member => member.UserId == userId)
            .Select(member => new JsonObject { ["id"] = member.OrganizationId })]));

    private HttpResponseMessage Join(Guid organizationId, Guid userId)
    {
        if (FailingJoins)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }

        return new HttpResponseMessage(
            Members.TryAdd((organizationId, userId), true) ? HttpStatusCode.Created : HttpStatusCode.Conflict);
    }
}
