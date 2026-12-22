using System.Net;
using System.Text;

namespace Platform.Keycloak.Tests;

public sealed class KeycloakClientTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Send_FirstCall_RequestsTokenWithClientCredentialsAndAuthorizes()
    {
        using var app = new KeycloakTestApp();

        using var response = await app.Client.GetAsync("organizations", Cancellation);

        var token = Assert.Single(app.TokenEndpoint.Requests);
        Assert.Equal("http://keycloak:8080/auth/realms/platform/protocol/openid-connect/token", token.Url);
        Assert.Equal(
            ["grant_type", "client_credentials", "client_id", "platform-api", "client_secret", KeycloakTestApp.StubCredential],
            token.Body!.Split('&', '='));
        var sent = Assert.Single(app.AdminApi.Requests);
        Assert.Equal("http://keycloak:8080/auth/admin/realms/platform/organizations", sent.Url);
        Assert.Equal("Bearer stub-token-1", sent.Authorization);
    }

    [Fact]
    public async Task Send_ConcurrentCalls_RequestOneToken()
    {
        using var app = new KeycloakTestApp();
        var release = new TaskCompletionSource();
        app.RespondToToken = async (_, ct) =>
        {
            await release.Task.WaitAsync(ct);
            return app.IssueToken();
        };
        var client = app.Client;

        var calls = Enumerable.Range(0, 20).Select(_ => client.GetAsync("organizations", Cancellation)).ToList();
        release.SetResult();
        await Task.WhenAll(calls);

        Assert.Single(app.TokenEndpoint.Requests);
        Assert.Equal(20, app.AdminApi.Requests.Count);
    }

    [Theory]
    [InlineData(269, 1)]
    [InlineData(270, 2)]
    public async Task Send_LaterCall_ReusesTokenUntil30SecondsBeforeExpiry(int seconds, int tokenRequests)
    {
        using var app = new KeycloakTestApp();
        using var first = await app.Client.GetAsync("organizations", Cancellation);

        app.Time.Advance(TimeSpan.FromSeconds(seconds));
        using var second = await app.Client.GetAsync("organizations", Cancellation);

        Assert.Equal(tokenRequests, app.TokenEndpoint.Requests.Count);
    }

    [Fact]
    public async Task Send_401_RenewsTokenAndRepeatsOnceWithBody()
    {
        using var app = new KeycloakTestApp();
        app.RespondToAdmin = (request, _) => Task.FromResult(new HttpResponseMessage(
            request.Authorization == "Bearer stub-token-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.Created));
        using var stream = new NonSeekableStream(Encoding.UTF8.GetBytes("""{"name":"stub"}"""));
        using var content = new StreamContent(stream);

        using var response = await app.Client.PostAsync("organizations", content, Cancellation);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, app.TokenEndpoint.Requests.Count);
        Assert.Equal(["""{"name":"stub"}""", """{"name":"stub"}"""], app.AdminApi.Requests.Select(r => r.Body));
        Assert.Equal("Bearer stub-token-2", app.AdminApi.Requests.Last().Authorization);
    }

    /// <summary>Guards the test above: without buffering in the client, the stub cannot receive the body twice.</summary>
    [Fact]
    public async Task Stub_UnbufferedNonSeekableBody_CannotBeSentTwice()
    {
        using var app = new KeycloakTestApp();
        using var invoker = new HttpMessageInvoker(app.AdminApi, disposeHandler: false);
        using var stream = new NonSeekableStream("stub"u8.ToArray());
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://keycloak:8080/")
        {
            Content = new StreamContent(stream),
        };
        using var first = await invoker.SendAsync(request, Cancellation);

        await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.SendAsync(request, Cancellation));
    }

    [Fact]
    public async Task Send_Second401_IsReturned()
    {
        using var app = new KeycloakTestApp();
        app.RespondToAdmin = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));

        using var response = await app.Client.GetAsync("organizations", Cancellation);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(2, app.AdminApi.Requests.Count);
        Assert.Equal(2, app.TokenEndpoint.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Send_ServerError_IsNotRepeated(HttpStatusCode status)
    {
        using var app = new KeycloakTestApp();
        app.RespondToAdmin = (_, _) => Task.FromResult(new HttpResponseMessage(status));
        using var content = new StringContent("{}");

        using var response = await app.Client.PostAsync("organizations", content, Cancellation);

        Assert.Equal(status, response.StatusCode);
        Assert.Single(app.AdminApi.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":"stub-response-body"}""")]
    [InlineData(HttpStatusCode.OK, "stub-response-body")]
    [InlineData(HttpStatusCode.OK, """{"error":"stub-response-body"}""")]
    public async Task Send_TokenRequestFails_ThrowsWithoutCredentialsOrBody(HttpStatusCode status, string body)
    {
        using var app = new KeycloakTestApp();
        app.RespondToToken = (_, _) => Task.FromResult(KeycloakTestApp.Json(body, status));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => app.Client.GetAsync("organizations", Cancellation));

        Assert.DoesNotContain("stub-response-body", exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(KeycloakTestApp.StubCredential, exception.ToString(), StringComparison.Ordinal);
        Assert.Empty(app.AdminApi.Requests);
    }

    [Fact]
    public async Task Send_AfterFailedTokenRequest_AsksAgain()
    {
        using var app = new KeycloakTestApp();
        app.RespondToToken = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<HttpRequestException>(() => app.Client.GetAsync("organizations", Cancellation));

        app.RespondToToken = (_, _) => Task.FromResult(app.IssueToken());
        using var response = await app.Client.GetAsync("organizations", Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Send_AdminApiSilentFor10Seconds_TimesOutWithoutRetry()
    {
        using var app = new KeycloakTestApp();
        var reached = new TaskCompletionSource();
        app.RespondToAdmin = async (_, ct) =>
        {
            reached.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        };
        var call = app.Client.GetAsync("organizations", Cancellation);
        await reached.Task.WaitAsync(Cancellation);

        app.Time.Advance(TimeSpan.FromSeconds(9));
        Assert.False(call.IsCompleted);
        app.Time.Advance(TimeSpan.FromSeconds(1));

        var exception = await Assert.ThrowsAsync<TaskCanceledException>(() => call);
        Assert.IsType<TimeoutException>(exception.InnerException);
        Assert.Single(app.AdminApi.Requests);
    }

    [Fact]
    public async Task Send_TokenEndpointSilentFor10Seconds_Throws()
    {
        using var app = new KeycloakTestApp();
        var reached = new TaskCompletionSource();
        app.RespondToToken = async (_, ct) =>
        {
            reached.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return app.IssueToken();
        };
        var call = app.Client.GetAsync("organizations", Cancellation);
        await reached.Task.WaitAsync(Cancellation);

        app.Time.Advance(TimeSpan.FromSeconds(10));

        await Assert.ThrowsAsync<HttpRequestException>(() => call);
    }

    [Fact]
    public async Task Logs_AtTraceLevel_HaveNoTokenCredentialOrBody()
    {
        using var app = new KeycloakTestApp();
        app.RespondToAdmin = (request, _) => Task.FromResult(KeycloakTestApp.Json(
            """{"value":"stub-response-body"}""",
            request.Authorization == "Bearer stub-token-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.OK));
        using var content = new StringContent("stub-request-body");
        using var response = await app.Client.PostAsync("organizations", content, Cancellation);

        app.Time.Advance(TimeSpan.FromHours(1));
        app.RespondToToken = (_, _) =>
            Task.FromResult(KeycloakTestApp.Json("stub-response-body", HttpStatusCode.BadRequest));
        await Assert.ThrowsAsync<HttpRequestException>(() => app.Client.GetAsync("organizations", Cancellation));

        var logs = string.Join('\n', app.Logs.Lines);
        Assert.Contains("System.Net.Http.HttpClient.AdminClient", logs, StringComparison.Ordinal);
        Assert.Contains($"System.Net.Http.HttpClient.{KeycloakTokenCache.HttpClientName}", logs, StringComparison.Ordinal);
        Assert.Contains("Authorization", logs, StringComparison.Ordinal);
        Assert.DoesNotContain("stub-token", logs, StringComparison.Ordinal);
        Assert.DoesNotContain(KeycloakTestApp.StubCredential, logs, StringComparison.Ordinal);
        Assert.DoesNotContain("-body", logs, StringComparison.Ordinal);
    }
}
