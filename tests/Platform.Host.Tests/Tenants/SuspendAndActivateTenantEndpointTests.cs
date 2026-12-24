using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.SharedKernel.Results;

namespace Platform.Host.Tests.Tenants;

public sealed class SuspendAndActivateTenantEndpointTests(PlatformApi api) : IClassFixture<PlatformApi>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_DisableAndEnableTheTenant_When_RequestsAreRepeated()
    {
        using var client = api.CreatePlatformAdminClient();
        var id = await CreateAsync(client, "lifecycle");

        // The second request of each pair finds the work done.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await AssertNoContentAsync(client, id, "suspend");
            Assert.True(api.Keycloak.Disabled.ContainsKey(id));
            Assert.Equal("suspended", await StatusAsync(id));
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await AssertNoContentAsync(client, id, "activate");
            Assert.False(api.Keycloak.Disabled.ContainsKey(id));
            Assert.Equal("active", await StatusAsync(id));
        }
    }

    [Fact]
    public async Task Should_RepairTheOrganization_When_ItDiffersFromTheStatus()
    {
        using var client = api.CreatePlatformAdminClient();
        var id = await CreateAsync(client, "repair");

        api.Keycloak.Disabled[id] = true;
        await AssertNoContentAsync(client, id, "activate");
        Assert.False(api.Keycloak.Disabled.ContainsKey(id));

        await AssertNoContentAsync(client, id, "suspend");
        api.Keycloak.Disabled.TryRemove(id, out _);
        await AssertNoContentAsync(client, id, "suspend");
        Assert.True(api.Keycloak.Disabled.ContainsKey(id));
    }

    [Theory]
    [InlineData("suspend", "active")]
    [InlineData("activate", "suspended")]
    public async Task Should_ReturnServerErrorAndKeepTheStatus_When_KeycloakFails(string action, string status)
    {
        using var client = api.CreatePlatformAdminClient();
        var id = await CreateAsync(client, $"fails_{action}");
        if (status == "suspended")
        {
            await AssertNoContentAsync(client, id, "suspend");
        }

        HttpResponseMessage response;
        api.Keycloak.Failing = true;
        try
        {
            response = await PostAsync(client, id, action);
        }
        finally
        {
            api.Keycloak.Failing = false;
        }

        using (response)
        {
            await AssertProblemAsync(response, HttpStatusCode.InternalServerError, GeneralErrorCodes.Unexpected);
        }

        Assert.Equal(status, await StatusAsync(id));
    }

    [Fact]
    public async Task Should_ReturnBusy_When_TheTenantStaysLocked()
    {
        using var client = api.CreatePlatformAdminClient();
        var id = await CreateAsync(client, "busy");
        await using var connection = await api.Database.OpenConnectionAsync(Cancellation);
        await using var transaction = await connection.BeginTransactionAsync(Cancellation);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM tenants.tenants WHERE id = $1 FOR UPDATE";
        command.Parameters.AddWithValue(id);
        await command.ExecuteNonQueryAsync(Cancellation);

        using var response = await PostAsync(client, id, "suspend");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "TENANT.BUSY");
    }

    [Theory]
    [InlineData("suspend")]
    [InlineData("activate")]
    public async Task Should_ReturnNotFoundWithoutCallingKeycloak_When_IdIsUnknown(string action)
    {
        using var client = api.CreatePlatformAdminClient();
        var id = Guid.NewGuid();

        using var response = await PostAsync(client, id, action);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "TENANT.NOT_FOUND");
        Assert.DoesNotContain(id, api.Keycloak.OrganizationRequests);
    }

    [Theory]
    [InlineData("suspend")]
    [InlineData("activate")]
    public async Task Should_ReturnUnauthorized_When_TokenIsMissing(string action)
    {
        using var client = api.CreateAnonymousClient();

        using var response = await PostAsync(client, Guid.NewGuid(), action);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized);
    }

    [Theory]
    [InlineData("suspend")]
    [InlineData("activate")]
    public async Task Should_ReturnForbidden_When_UserBelongsToATenant(string action)
    {
        using var client = api.CreateTenantUserClient();

        using var response = await PostAsync(client, Guid.NewGuid(), action);

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden);
    }

    private static async Task<Guid> CreateAsync(HttpClient client, string key)
    {
        var body = new JsonObject
        {
            ["key"] = key,
            ["name"] = "Acme Inc",
            ["locale"] = "es",
            ["timeZone"] = "America/La_Paz",
            ["localCurrency"] = "BOB",
        };
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/tenants", UriKind.Relative),
            body,
            Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        return created!["id"]!.GetValue<Guid>();
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid id, string action) =>
        client.PostAsync(new Uri($"/api/tenants/{id}/{action}", UriKind.Relative), null, Cancellation);

    private static async Task AssertNoContentAsync(HttpClient client, Guid id, string action)
    {
        using var response = await PostAsync(client, id, action);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(Cancellation);
        Assert.Equal(code, problem!["code"]!.GetValue<string>());
    }

    private async Task<string?> StatusAsync(Guid id)
    {
        await using var command = api.Database.CreateCommand("SELECT status FROM tenants.tenants WHERE id = $1");
        command.Parameters.AddWithValue(id);
        return (string?)await command.ExecuteScalarAsync(Cancellation);
    }
}
