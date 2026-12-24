using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using static Platform.Testing.Tests.KeycloakAdminApi;

namespace Platform.Testing.Tests;

/// <summary>
/// Calls that would damage <c>superadmin</c> if the realm allowed them (ADR-0015). This class has a container of its
/// own, so that a failure cannot break the tests that share the one of <see cref="KeycloakGroup"/>.
/// </summary>
[Trait("Category", "E2E")]
public sealed class KeycloakSuperadminTests(KeycloakFixture keycloak) : IClassFixture<KeycloakFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Forbid_When_ProvisionerRemovesLogsOutOrEnrollsSuperadmin()
    {
        var key = NewKey();
        using var admin = keycloak.CreateAdminApiClient(await keycloak.GetAdminTokenAsync(Cancellation));
        using var provisioner = keycloak.CreateAdminApiClient(await keycloak.GetProvisionerTokenAsync(Cancellation));
        var users = await admin.GetFromJsonAsync<JsonNode>(
            Path($"users?username={KeycloakFixture.SuperadminUsername}&exact=true"),
            Cancellation);
        var superadmin = (string)Assert.Single(users!.AsArray())!["id"]!;
        using var organization = await provisioner.CreateOrganizationAsync(key);
        Assert.Equal(HttpStatusCode.Created, organization.StatusCode);
        var members = $"organizations/{organization.Headers.Location!.Segments[^1]}/members";
        var session = await keycloak.LogInAsync(
            KeycloakFixture.SuperadminUsername,
            keycloak.SuperadminPassword,
            Cancellation);

        using var logout = await provisioner.PostAsync(Path($"users/{superadmin}/logout"), null, Cancellation);
        using var enroll = await provisioner.PostAsJsonAsync(Path(members), superadmin, Cancellation);
        using var delete = await provisioner.DeleteAsync(Path($"users/{superadmin}"), Cancellation);

        Assert.Equal(
            [HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden],
            [logout.StatusCode, enroll.StatusCode, delete.StatusCode]);
        Assert.NotNull(await keycloak.RefreshAsync(session.RefreshToken, Cancellation));
        var enrolled = await admin.GetFromJsonAsync<JsonNode>(Path(members), Cancellation);
        Assert.Empty(enrolled!.AsArray());
        using var read = await admin.GetAsync(Path($"users/{superadmin}"), Cancellation);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Fact]
    public async Task Should_RefuseConnection_When_PortIsReachedFromTheNetwork()
    {
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up)
            .SelectMany(network => network.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
            .ToList();

        foreach (var address in addresses)
        {
            foreach (var port in keycloak.PublishedPorts)
            {
                using var client = new TcpClient();
                await Assert.ThrowsAnyAsync<SocketException>(
                    async () => await client.ConnectAsync(address, port, Cancellation));
            }
        }
    }
}
