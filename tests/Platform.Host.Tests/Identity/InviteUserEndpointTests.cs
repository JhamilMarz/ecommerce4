using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Identity;

public sealed class InviteUserEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private const string EmailTaken = "IDENTITY.EMAIL_TAKEN";

    private static readonly Uri _users = new("/api/identity/users", UriKind.Relative);

    private readonly Guid _tenantId = Guid.NewGuid();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_AddAPendingMemberOfTheCallersTenantAndSendTheInvitation_When_BodyIsValid()
    {
        using var client = CreateInviterClient();

        using var response = await PostAsync(client, Body("Valid@acme.test"));

        var id = Assert.Single(api.Keycloak.UsersWith("valid@acme.test"));
        await AssertCreatedAsync(response, id, invitationSent: true);
        Assert.Equal([_tenantId], TenantsOf(id));
        var expected = new JsonObject
        {
            ["username"] = "valid@acme.test",
            ["email"] = "valid@acme.test",
            ["emailVerified"] = false,
            ["enabled"] = true,
            ["firstName"] = "Zoraida",
            ["lastName"] = "Quisbert Ñáñez",
            ["requiredActions"] = new JsonArray("UPDATE_PASSWORD", "VERIFY_EMAIL"),
            ["attributes"] = new JsonObject
            {
                ["locale"] = new JsonArray("es"),
                ["zoneinfo"] = new JsonArray("America/La_Paz"),
            },
            ["id"] = id,
            ["createdTimestamp"] = 1_700_000_000_000,
        };
        Assert.Equal(expected.ToJsonString(), api.Keycloak.Users[id].ToJsonString());
        Assert.Equal(
            "?client_id=fake-spa&redirect_uri=https%3A%2F%2Ffake-spa.test%2F&lifespan=86400",
            Assert.Single(api.Keycloak.Invitations, sent => sent.UserId == id).Query);
    }

    /// <summary>The user is active or pending, and belongs to this tenant, to another one or to none.</summary>
    [Theory]
    [InlineData("active-own", false, "own")]
    [InlineData("pending-own", true, "own")]
    [InlineData("active-other", false, "other")]
    [InlineData("pending-other", true, "other")]
    [InlineData("active-none", false, "none")]
    public async Task Should_ReturnConflictAndNotChangeTheUser_When_EmailExists(string name, bool pending, string tenant)
    {
        var email = $"{name}@acme.test";
        Guid[] tenants = tenant switch
        {
            "own" => [_tenantId],
            "other" => [Guid.NewGuid()],
            _ => [],
        };
        var id = api.Keycloak.AddUser(email, pending, tenants);
        var before = api.Keycloak.Users[id].ToJsonString();
        using var client = CreateInviterClient();

        using var response = await PostAsync(client, Body(email));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, EmailTaken);
        Assert.Equal([id], api.Keycloak.UsersWith(email));
        Assert.Equal(before, api.Keycloak.Users[id].ToJsonString());
        Assert.Equal(tenants, TenantsOf(id));
        Assert.DoesNotContain(api.Keycloak.Invitations, sent => sent.UserId == id);
    }

    [Fact]
    public async Task Should_CompleteTheSameUser_When_JoiningTheTenantFailedBefore()
    {
        const string Email = "retried@acme.test";
        using var client = CreateInviterClient();

        api.Keycloak.FailingJoins = true;
        try
        {
            using var failed = await PostAsync(client, Body(Email));
            await AssertProblemAsync(failed, HttpStatusCode.InternalServerError, GeneralErrorCodes.Unexpected);
        }
        finally
        {
            api.Keycloak.FailingJoins = false;
        }

        var id = Assert.Single(api.Keycloak.UsersWith(Email));
        Assert.Empty(TenantsOf(id));

        using var retried = await PostAsync(client, Body(Email));

        await AssertCreatedAsync(retried, id, invitationSent: true);
        Assert.Equal([id], api.Keycloak.UsersWith(Email));
        Assert.Equal([_tenantId], TenantsOf(id));
    }

    [Fact]
    public async Task Should_CreateTheUserAndWarnOnce_When_TheEmailFails()
    {
        using var client = CreateInviterClient();

        HttpResponseMessage response;
        api.Keycloak.FailingEmails = true;
        try
        {
            response = await PostAsync(client, Body("no-mail@acme.test"));
        }
        finally
        {
            api.Keycloak.FailingEmails = false;
        }

        using (response)
        {
            var id = Assert.Single(api.Keycloak.UsersWith("no-mail@acme.test"));
            await AssertCreatedAsync(response, id, invitationSent: false);
            Assert.Equal([_tenantId], TenantsOf(id));
            Assert.Single(
                api.Logs.Entries,
                entry => entry.Level == LogLevel.Warning
                    && entry.Text.Contains(id.ToString(), StringComparison.Ordinal));
        }
    }

    /// <summary>Success, conflict, failed join and failed email: no line of any level or category has them.</summary>
    [Fact]
    public async Task Should_LogIdsOnly_When_InvitingUsers()
    {
        using var client = CreateInviterClient();
        var body = Body("private.person@acme.test");

        api.Keycloak.FailingJoins = true;
        api.Keycloak.FailingEmails = true;
        try
        {
            using var failed = await PostAsync(client, body);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            api.Keycloak.FailingJoins = false;
            using var created = await PostAsync(client, body);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var taken = await PostAsync(client, body);
            Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        }
        finally
        {
            api.Keycloak.FailingJoins = false;
            api.Keycloak.FailingEmails = false;
        }

        var id = Assert.Single(api.Keycloak.UsersWith("private.person@acme.test"));
        var lines = api.Logs.Entries.Select(entry => entry.Text).ToList();
        Assert.Contains(lines, line => line.Contains($"User {id} invited to tenant {_tenantId}", StringComparison.Ordinal));
        Assert.All(
            (string[])["private.person", "Zoraida", "Quisbert"],
            personal => Assert.DoesNotContain(
                lines,
                line => line.Contains(personal, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Field, its value (null: the field is missing) and the expected code.</summary>
    public static TheoryData<string, string?, string> InvalidFields
    {
        get
        {
            var data = new TheoryData<string, string?, string>
            {
                { "email", null, ValidationErrorCodes.Required },
                { "email", " ", ValidationErrorCodes.Required },
                { "email", $"a@{string.Join('.', Enumerable.Repeat(new string('d', 62), 4))}.d", ValidationErrorCodes.MaxLength },
                { "email", "invalid", ValidationErrorCodes.InvalidFormat },
                { "email", "invalid@localhost", ValidationErrorCodes.InvalidFormat },
                { "email", "in valid@acme.test", ValidationErrorCodes.InvalidFormat },
                { "email", "in..valid@acme.test", ValidationErrorCodes.InvalidFormat },
                { "email", "in@valid@acme.test", ValidationErrorCodes.InvalidFormat },
                { "email", "inválid@acme.test", ValidationErrorCodes.InvalidFormat },
                { "email", "invalid@-acme.test", ValidationErrorCodes.InvalidFormat },
                { "email", "invalid@acme.test\n", ValidationErrorCodes.InvalidFormat },
                { "email", $"{new string('a', 65)}@acme.test", ValidationErrorCodes.InvalidFormat },
                { "locale", null, ValidationErrorCodes.Required },
                { "locale", "fr", ValidationErrorCodes.Invalid },
                { "timeZone", null, ValidationErrorCodes.Required },
                { "timeZone", "America/Nowhere", ValidationErrorCodes.Invalid },
                { "timeZone", "America//La_Paz", ValidationErrorCodes.Invalid },
                { "timeZone", "posix/America/La_Paz", ValidationErrorCodes.Invalid },
            };
            foreach (var name in (string[])["firstName", "lastName"])
            {
                data.Add(name, null, ValidationErrorCodes.Required);
                data.Add(name, "   ", ValidationErrorCodes.Required);
                data.Add(name, new string('a', 256), ValidationErrorCodes.MaxLength);
                data.Add(name, "An\0a", ValidationErrorCodes.InvalidFormat);
                data.Add(name, "An\na", ValidationErrorCodes.InvalidFormat);
                data.Add(name, "An\u2028a", ValidationErrorCodes.InvalidFormat);
                data.Add(name, "<Ana", ValidationErrorCodes.InvalidFormat);
                data.Add(name, "Ana>", ValidationErrorCodes.InvalidFormat);
                data.Add(name, "Ana & Co", ValidationErrorCodes.InvalidFormat);
                data.Add(name, "acme.test/Ana", ValidationErrorCodes.InvalidFormat);
                foreach (var disguise in "\u200B\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069")
                {
                    data.Add(name, $"An{disguise}a", ValidationErrorCodes.InvalidFormat);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task Should_ReturnTheFieldCode_When_FieldIsInvalid(string field, string? value, string code)
    {
        using var client = CreateInviterClient();
        var body = Body("invalid-field@acme.test");
        body.Remove(field);
        if (value is not null)
        {
            body[field] = value;
        }

        var users = api.Keycloak.Users.Count;
        using var response = await PostAsync(client, body);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, GeneralErrorCodes.Validation);
        var expected = new JsonObject { [field] = new JsonArray(code) };
        Assert.Equal(expected.ToJsonString(), problem["errors"]!.ToJsonString());
        Assert.Equal(users, api.Keycloak.Users.Count);
    }

    [Theory]
    [InlineData("email", "a.b+c_d-e@mail.acme-group.test")]
    [InlineData("firstName", "Jean-Luc O'Neil, Jr.")]
    [InlineData("lastName", "李")]
    public async Task Should_CreateTheUser_When_FieldIsUnusualButValid(string field, string value)
    {
        using var client = CreateInviterClient();
        var body = Body($"unusual-{field}@acme.test");
        body[field] = value;

        using var response = await PostAsync(client, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("zwnj", "An\u200Ca")]
    [InlineData("zwj", "An\u200Da")]
    public async Task Should_CreateTheUser_When_NameHasAZeroWidthJoiner(string id, string value)
    {
        using var client = CreateInviterClient();
        var body = Body($"joiner-{id}@acme.test");
        body["firstName"] = value;

        using var response = await PostAsync(client, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Should_ReturnUnauthorized_When_TokenIsMissing()
    {
        using var client = api.CreateAnonymousClient();

        using var response = await PostAsync(client, Body("anonymous@acme.test"));

        await AssertRefusedAsync(response, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
    }

    [Fact]
    public async Task Should_ReturnForbidden_When_UserHasOtherPermissions()
    {
        using var client = api.CreateTenantUserClient(_tenantId, PlatformApi.SettingsEditorRole);

        using var response = await PostAsync(client, Body("anonymous@acme.test"));

        await AssertRefusedAsync(response, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    [Fact]
    public async Task Should_ReturnForbidden_When_UserIsPlatformAdmin()
    {
        using var client = api.CreatePlatformAdminClient();

        using var response = await PostAsync(client, Body("anonymous@acme.test"));

        await AssertRefusedAsync(response, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    private static JsonObject Body(string email) => new()
    {
        ["email"] = email,
        ["firstName"] = "Zoraida",
        ["lastName"] = "Quisbert Ñáñez",
        ["locale"] = "es",
        ["timeZone"] = "America/La_Paz",
    };

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, JsonObject body) =>
        client.PostAsJsonAsync(_users, body, Cancellation);

    private static async Task AssertCreatedAsync(HttpResponseMessage response, Guid id, bool invitationSent)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/identity/users/{id}", response.Headers.Location?.OriginalString);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        var expected = new JsonObject { ["id"] = id, ["invitationSent"] = invitationSent };
        Assert.Equal(expected.ToJsonString(), body!.ToJsonString());
    }

    private static async Task<JsonObject> AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        Assert.Equal(code, problem!["code"]!.GetValue<string>());
        return problem;
    }

    private async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        await AssertProblemAsync(response, status, code);
        Assert.Empty(api.Keycloak.UsersWith("anonymous@acme.test"));
    }

    private HttpClient CreateInviterClient() => api.CreateTenantUserClient(_tenantId, PlatformApi.UserInviterRole);

    private List<Guid> TenantsOf(Guid userId) =>
        [.. api.Keycloak.Members.Keys.Where(member => member.UserId == userId).Select(member => member.OrganizationId)];
}
