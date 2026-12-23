using System.Net.Http.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;

namespace Platform.Testing;

/// <summary>An email that Keycloak sent, as Mailpit received it.</summary>
public sealed record ReceivedEmail(string From, IReadOnlyList<string> To, string Subject, string Text);

public sealed partial class KeycloakFixture
{
    /// <summary>Must match the mailpit service of deploy/docker-compose.yml.</summary>
    public const string MailpitImage = "axllent/mailpit:v1.30.0";

    /// <summary>Sender address of the emails of the realm.</summary>
    public const string SenderAddress = "no-reply@platform.local";

    private const string MailpitHost = "mailpit";
    private const int SmtpPort = 1025;
    private const int MailpitHttpPort = 8025;
    private const long MailpitMemoryLimitBytes = 128L * 1024 * 1024;

    private INetwork? _network;
    private IContainer? _mailpit;

    private Uri MailpitAddress => _mailpit is null
        ? throw new InvalidOperationException("The Mailpit container is not started.")
        : new Uri($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(MailpitHttpPort)}");

    /// <summary>
    /// Emails received for one recipient, newest first (at most 50). Keycloak sends before it answers the request
    /// that causes the email, so there is nothing to wait for.
    /// </summary>
    public async Task<IReadOnlyList<ReceivedEmail>> GetEmailsAsync(
        string recipient,
        CancellationToken cancellationToken = default)
    {
        var query = Uri.EscapeDataString($"to:\"{recipient}\"");
        var found = await _http.GetFromJsonAsync<MailpitSearch>(
            new Uri(MailpitAddress, $"api/v1/search?query={query}"),
            cancellationToken);
        var emails = new List<ReceivedEmail>();
        foreach (var summary in found!.Messages)
        {
            var message = await _http.GetFromJsonAsync<MailpitMessage>(
                new Uri(MailpitAddress, $"api/v1/message/{summary.Id}"),
                cancellationToken);
            emails.Add(new ReceivedEmail(
                message!.From.Address,
                [.. message.To.Select(to => to.Address)],
                message.Subject,
                message.Text));
        }

        return emails;
    }

    /// <summary>Starts Mailpit in a new network, which Keycloak joins to reach it.</summary>
    private async Task<INetwork> StartMailpitAsync()
    {
        var network = new NetworkBuilder();
        var mailpit = new ContainerBuilder(MailpitImage)
            .WithPortBinding(MailpitHttpPort, assignRandomHostPort: true)
            .WithCreateParameterModifier(parameters => parameters.HostConfig!.Memory = MailpitMemoryLimitBytes)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                request => request.ForPort(MailpitHttpPort).ForPath("/readyz")));
        if (_dockerEndpoint is not null)
        {
            network = network.WithDockerEndpoint(_dockerEndpoint);
            mailpit = mailpit.WithDockerEndpoint(_dockerEndpoint);
        }

        _network = network.Build();
        await _network.CreateAsync();
        _mailpit = mailpit.WithNetwork(_network).WithNetworkAliases(MailpitHost).Build();
        await _mailpit.StartAsync();
        return _network;
    }

    private async ValueTask DisposeMailpitAsync()
    {
        if (_mailpit is not null)
        {
            await _mailpit.DisposeAsync();
            _mailpit = null;
        }

        if (_network is not null)
        {
            await _network.DisposeAsync();
            _network = null;
        }
    }

    private sealed record MailpitSearch(IReadOnlyList<MailpitSummary> Messages);

    private sealed record MailpitSummary(string Id);

    private sealed record MailpitAddressEntry(string Address);

    private sealed record MailpitMessage(
        MailpitAddressEntry From,
        IReadOnlyList<MailpitAddressEntry> To,
        string Subject,
        string Text);
}
