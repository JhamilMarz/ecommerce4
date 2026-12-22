using System.Net;
using System.Net.Http.Headers;

namespace Platform.Keycloak;

/// <summary>
/// Authorizes Admin API requests with the service account token and limits each attempt to 10 s. The only
/// repeated request is one answered with 401, which Keycloak did not execute.
/// </summary>
internal sealed class KeycloakTokenHandler(KeycloakTokenCache tokens, TimeProvider timeProvider) : DelegatingHandler
{
    internal static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.Content is not null)
        {
            // A stream body can be read only once unless it is buffered before the first attempt.
            await request.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
        }

        var token = await tokens.GetAsync(rejected: null, cancellationToken).ConfigureAwait(false);
        var response = await AttemptAsync(request, token, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        response.Dispose();
        token = await tokens.GetAsync(rejected: token, cancellationToken).ConfigureAwait(false);
        return await AttemptAsync(request, token, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> AttemptAsync(
        HttpRequestMessage request,
        string token,
        CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var timeout = new CancellationTokenSource(AttemptTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        HttpResponseMessage? response = null;
        try
        {
            response = await base.SendAsync(request, linked.Token).ConfigureAwait(false);
            // The body counts against the timeout too; HttpClient would read it without one.
            await response.Content.LoadIntoBufferAsync(linked.Token).ConfigureAwait(false);
            return response;
        }
        catch (OperationCanceledException exception)
            when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            response?.Dispose();

            // Same shape as the timeout of HttpClient.
            throw new TaskCanceledException(
                "The Keycloak Admin API request timed out.",
                new TimeoutException(exception.Message, exception));
        }
        catch
        {
            response?.Dispose();
            throw;
        }
    }
}
