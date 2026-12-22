using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Platform.Keycloak;

/// <summary>
/// Access token of the service account, one per process. Concurrent callers share one token request and its
/// outcome; a failure is not cached.
/// </summary>
internal sealed class KeycloakTokenCache(
    IHttpClientFactory clients,
    IOptions<PlatformKeycloakOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>Name of the <see cref="HttpClient"/> that requests tokens.</summary>
    internal const string HttpClientName = "Platform.Keycloak.Token";

    private static readonly TimeSpan _expiryMargin = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private CachedToken? _cached;
    private Task<string>? _pending;

    /// <param name="rejected">A token the Admin API answered 401 to; it is never returned again from the cache.</param>
    /// <param name="cancellationToken">Stops the wait of this caller, not the shared request.</param>
    public Task<string> GetAsync(string? rejected, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_cached is { } token && token.Value != rejected && timeProvider.GetUtcNow() < token.RenewAt)
            {
                return Task.FromResult(token.Value);
            }

            if (_pending is null || _pending.IsCompleted)
            {
                // Not tied to one caller: others wait for it too. It has its own timeout.
                _pending = Task.Run(RequestAsync, CancellationToken.None);
            }

            return _pending.WaitAsync(cancellationToken);
        }
    }

    private async Task<string> RequestAsync()
    {
        var settings = options.Value;
        var requestedAt = timeProvider.GetUtcNow();
        using var timeout = new CancellationTokenSource(KeycloakTokenHandler.AttemptTimeout, timeProvider);
        using var client = clients.CreateClient(HttpClientName);
        client.Timeout = Timeout.InfiniteTimeSpan;
        using var form = new FormUrlEncodedContent(
        [
            new("grant_type", "client_credentials"),
            new("client_id", settings.ClientId!),
            new("client_secret", settings.ClientSecret!),
        ]);

        TokenResponse? body;
        try
        {
            using var response = await client.PostAsync(KeycloakUrls.Token(settings), form, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"The Keycloak token request failed with status {(int)response.StatusCode}.",
                    inner: null,
                    response.StatusCode);
            }

            body = await response.Content
                .ReadFromJsonAsync(KeycloakJsonContext.Default.TokenResponse, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new HttpRequestException("The Keycloak token request timed out.");
        }
        catch (JsonException)
        {
            // No inner exception: its message can quote the body.
            throw new HttpRequestException("The Keycloak token response is not valid JSON.");
        }

        if (body is null || string.IsNullOrWhiteSpace(body.AccessToken))
        {
            throw new HttpRequestException("The Keycloak token response has no access token.");
        }

        lock (_gate)
        {
            _cached = new CachedToken(body.AccessToken, requestedAt + TimeSpan.FromSeconds(body.ExpiresIn) - _expiryMargin);
        }

        return body.AccessToken;
    }

    // Classes, not records: a generated ToString would print the token.
    private sealed class CachedToken(string value, DateTimeOffset renewAt)
    {
        public string Value { get; } = value;

        public DateTimeOffset RenewAt { get; } = renewAt;
    }
}

internal sealed class TokenResponse
{
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}

[JsonSerializable(typeof(TokenResponse))]
internal sealed partial class KeycloakJsonContext : JsonSerializerContext;
