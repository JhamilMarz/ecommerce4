using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Platform.Testing.Tests;

/// <summary>One Keycloak container shared by the classes of this group, started only when one of them runs.</summary>
[CollectionDefinition(Name)]
public sealed class KeycloakGroup : ICollectionFixture<KeycloakFixture>
{
    public const string Name = "Keycloak";
}

/// <summary>Calls to the Admin API of the realm that several test classes need.</summary>
internal static class KeycloakAdminApi
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static string NewKey() => $"t{Guid.NewGuid():N}"[..20];

    /// <summary>Client whose relative URIs start at <c>admin/realms/platform/</c>.</summary>
    public static HttpClient CreateAdminApiClient(this KeycloakFixture keycloak, string token)
    {
        var client = new HttpClient
        {
            BaseAddress = new Uri(keycloak.BaseAddress, $"admin/realms/{KeycloakFixture.Realm}/"),
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static Uri Path(string path) => new(path, UriKind.Relative);

    public static Task<HttpResponseMessage> CreateOrganizationAsync(this HttpClient client, string key) =>
        client.PostAsJsonAsync(
            Path("organizations"),
            new
            {
                name = key,
                alias = key,
                domains = new[] { new { name = $"{key}.test" } },
            },
            Cancellation);

    /// <summary>Creates the user <c>member-{key}</c> and returns its id.</summary>
    public static async Task<string> CreateUserAsync(
        this HttpClient client,
        string key,
        string password,
        Dictionary<string, string[]>? attributes = null)
    {
        using var response = await client.PostAsJsonAsync(
            Path("users"),
            new
            {
                username = $"member-{key}",
                email = $"member@{key}.test",
                emailVerified = true,
                firstName = "Test",
                lastName = "Member",
                enabled = true,
                attributes,
                credentials = new[] { new { type = "password", value = password, temporary = false } },
            },
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return response.Headers.Location!.Segments[^1];
    }
}
