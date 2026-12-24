using System.Text.Json.Nodes;

namespace Platform.Testing.Tests;

/// <summary>Rules of the realm file that need no Keycloak (ADR-0015).</summary>
public sealed class KeycloakRealmTests
{
    /// <summary>Privileged accounts that the provisioner may manage, each with the reason.</summary>
    private static readonly Dictionary<string, string> _notExcluded = new()
    {
        ["service-account-platform-provisioner"] =
            "The caller itself: whoever can act as this account already has its client secret.",
    };

    /// <summary>Scopes that the permission of an excluded user must cover.</summary>
    private static readonly string[] _excludedScopes =
        ["view", "manage", "map-roles", "manage-group-membership", "impersonate", "reset-password", "delegate"];

    [Fact]
    public void Should_ExcludeFromProvisioner_When_UserIsPrivileged()
    {
        Assert.Empty(FindUnprotected(ReadRealm()));
    }

    [Theory]
    [InlineData("""{ "username": "other", "realmRoles": ["platform-admin"] }""")]
    [InlineData("""{ "username": "other", "id": "1", "clientRoles": { "realm-management": ["view-users"] } }""")]
    [InlineData("""{ "username": "other", "groups": ["/admins"] }""")]
    public void Should_ReportUser_When_PrivilegedAndNotExcluded(string user)
    {
        var realm = ReadRealm();
        realm["users"]!.AsArray().Add(JsonNode.Parse(user));

        Assert.Equal(["other"], FindUnprotected(realm));
    }

    /// <summary>
    /// Users and service accounts with a realm or <c>realm-management</c> role (or a group, which can give one) that
    /// the provisioner can manage.
    /// </summary>
    private static List<string> FindUnprotected(JsonNode realm)
    {
        var excluded = ExcludedIds(realm);
        return [.. realm["users"]!.AsArray()
            .Where(user => HasItems(user!["realmRoles"])
                || HasItems(user["clientRoles"]?["realm-management"])
                || HasItems(user["groups"]))
            .Where(user => (string?)user!["id"] is not { } id || !excluded.Contains(id))
            .Select(user => (string)user!["username"]!)
            .Where(username => !_notExcluded.ContainsKey(username))];
    }

    /// <summary>
    /// Ids of the users of a permission that nobody passes: it requires to be the provisioner and not to be it.
    /// </summary>
    private static HashSet<string> ExcludedIds(JsonNode realm)
    {
        var client = Assert.Single(
            realm["clients"]!.AsArray(),
            item => (string?)item!["clientId"] == "admin-permissions");
        return [.. client!["authorizationSettings"]!["policies"]!.AsArray()
            .Where(policy => (string?)policy!["type"] == "scope"
                && (string?)policy["decisionStrategy"] == "UNANIMOUS"
                && (string?)policy["config"]!["defaultResourceType"] == "Users"
                && Strings(policy, "applyPolicies").Contains("is-provisioner")
                && Strings(policy, "applyPolicies").Contains("is-not-provisioner")
                && !_excludedScopes.Except(Strings(policy, "scopes")).Any())
            .SelectMany(policy => Strings(policy!, "resources"))];
    }

    /// <summary>The import keeps the lists of a permission as JSON inside a string.</summary>
    private static string[] Strings(JsonNode policy, string name) =>
        [.. JsonNode.Parse((string)policy["config"]![name]!)!.AsArray().Select(item => (string)item!)];

    private static bool HasItems(JsonNode? list) => list is JsonArray { Count: > 0 };

    private static JsonNode ReadRealm()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Platform.slnx")))
        {
            directory = directory.Parent;
        }

        var root = directory?.FullName ?? throw new InvalidOperationException("Platform.slnx not found.");
        return JsonNode.Parse(File.ReadAllText(Path.Combine(root, "deploy", "keycloak", "platform-realm.json")))!;
    }
}
