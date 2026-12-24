using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;
using Platform.Web.ErrorLog;
using Platform.Web.Problems;

namespace Platform.Web.Tests;

public sealed class ExceptionHandlingTests
{
    private const string Secret = "secret-exception-message";

    public static TheoryData<string> HostEnvironments => [Environments.Development, Environments.Production];

    [Theory]
    [MemberData(nameof(HostEnvironments))]
    public async Task Should_HideExceptionAndLogOnce_When_EndpointThrows(string environment)
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await TestApp.StartAsync(MapEndpoints, environment: environment, logs: logs);
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(Relative("/throw"), TestContext.Current.CancellationToken);

        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        AssertProblem(response, text, HttpStatusCode.InternalServerError, GeneralErrorCodes.Unexpected);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(InvalidOperationException), text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(ExceptionHandlingTests), text, StringComparison.Ordinal);

        var error = Assert.Single(logs.Entries, e => e.Level >= LogLevel.Error);
        Assert.Equal(LogLevel.Error, error.Level);
        Assert.EndsWith("GlobalExceptionHandler", error.Category, StringComparison.Ordinal);
        Assert.Null(error.Exception);
        Assert.DoesNotContain(Secret, error.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(InvalidOperationException).FullName!, error.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(ExceptionHandlingTests), error.Message, StringComparison.Ordinal);
        using var body = JsonDocument.Parse(text);
        Assert.Contains(body.RootElement.GetProperty("traceId").GetString()!, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET", "/unknown", HttpStatusCode.NotFound, GeneralErrorCodes.NotFound)]
    [InlineData("DELETE", "/throw", HttpStatusCode.MethodNotAllowed, GeneralErrorCodes.MethodNotAllowed)]
    [InlineData("GET", "/status/401", HttpStatusCode.Unauthorized, GeneralErrorCodes.Unauthorized)]
    [InlineData("GET", "/status/403", HttpStatusCode.Forbidden, GeneralErrorCodes.Forbidden)]
    [InlineData("GET", "/status/409", HttpStatusCode.Conflict, GeneralErrorCodes.Conflict)]
    [InlineData("GET", "/status/418", (HttpStatusCode)418, GeneralErrorCodes.Validation)]
    [InlineData("GET", "/status/429", HttpStatusCode.TooManyRequests, GeneralErrorCodes.RateLimited)]
    [InlineData("GET", "/status/503", HttpStatusCode.ServiceUnavailable, GeneralErrorCodes.Unexpected)]
    public async Task Should_ReturnGenericCode_When_ResponseIsEmptyError(
        string method,
        string path,
        HttpStatusCode status,
        string code)
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), Relative(path));
        request.Headers.Accept.ParseAdd("text/html");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        AssertProblem(response, text, status, code);
    }

    [Theory]
    [MemberData(nameof(HostEnvironments))]
    public async Task Should_ReturnValidationWithoutErrors_When_JsonIsInvalid(string environment)
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await TestApp.StartAsync(MapEndpoints, environment: environment, logs: logs);
        using var client = app.GetTestClient();
        using var content = new StringContent("{ not json", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(Relative("/items"), content, TestContext.Current.CancellationToken);

        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        AssertProblem(response, text, HttpStatusCode.BadRequest, GeneralErrorCodes.Validation);
        using var body = JsonDocument.Parse(text);
        Assert.False(body.RootElement.TryGetProperty("errors", out _));
        Assert.False(body.RootElement.TryGetProperty("detail", out _));
        Assert.DoesNotContain(logs.Entries, e => e.Level >= LogLevel.Error);
    }

    [Theory]
    [MemberData(nameof(HostEnvironments))]
    public async Task Should_ReturnUnsupportedMediaType_When_ContentTypeIsWrong(string environment)
    {
        await using var app = await TestApp.StartAsync(MapEndpoints, environment: environment);
        using var client = app.GetTestClient();
        using var content = new StringContent("name", Encoding.UTF8, "text/plain");

        using var response = await client.PostAsync(Relative("/items"), content, TestContext.Current.CancellationToken);

        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        AssertProblem(response, text, HttpStatusCode.UnsupportedMediaType, GeneralErrorCodes.UnsupportedMediaType);
    }

    [Fact]
    public async Task Should_NotLogError_When_ClientAbortsRequest()
    {
        using var logs = new CapturingLoggerProvider();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await TestApp.StartAsync(
            endpoints => endpoints.MapGet("/slow", async (CancellationToken cancellationToken) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }),
            logs: logs,
            outer: async (context, next) =>
            {
                try
                {
                    await next(context);
                }
                finally
                {
                    finished.SetResult();
                }
            });
        using var client = app.GetTestClient();
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var request = client.GetAsync(Relative("/slow"), abort.Token);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        await abort.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.DoesNotContain(logs.Entries, e => e.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task Should_KeepResponse_When_EndpointWroteProblemDetails()
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(Relative("/own-problem"), TestContext.Current.CancellationToken);

        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        AssertProblem(response, text, HttpStatusCode.NotFound, "TENANT.NOT_FOUND");
    }

    [Fact]
    public async Task Should_CutResponseAndRecordOnce_When_EndpointThrowsAfterResponseStarted()
    {
        using var logs = new CapturingLoggerProvider();
        var errorLog = new ListErrorLog();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await TestApp.StartAsync(
            endpoints => endpoints.MapGet("/items/{id}", async (HttpContext context) =>
            {
                context.Response.ContentType = "text/plain";
                await context.Response.WriteAsync("partial", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                await received.Task;
                throw new InvalidOperationException(Secret, new ArgumentException(Secret));
            }),
            logs: logs,
            configure: builder => builder.Services.AddSingleton<IErrorLog>(errorLog),
            kestrel: true);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        using var response = await client.GetAsync(
            Relative("/items/42"),
            HttpCompletionOption.ResponseHeadersRead,
            TestContext.Current.CancellationToken);
        received.SetResult();

        // The status is already sent; the body must end broken, not look complete.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Assert.ThrowsAnyAsync<HttpRequestException>(
            () => response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        // Waits for the request to end, so every log record is there.
        await app.StopAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains(Secret, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Entries, e => e.Exception is not null);
        var logged = Assert.Single(logs.Entries, e => e.Level >= LogLevel.Error);
        Assert.Contains(typeof(InvalidOperationException).FullName!, logged.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(ArgumentException).FullName!, logged.Message, StringComparison.Ordinal);
        Assert.Contains("/items/{id}", logged.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("/items/42", logged.Message, StringComparison.Ordinal);

        var recorded = Assert.Single(errorLog.Errors);
        Assert.Equal(GeneralErrorCodes.Unexpected, recorded.Code);
        Assert.IsType<InvalidOperationException>(recorded.Exception);
        Assert.Equal("GET", recorded.Method);
        Assert.Equal("/items/42", recorded.Path);
        Assert.StartsWith("00-", recorded.TraceId, StringComparison.Ordinal);
        Assert.Contains(recorded.TraceId!, logged.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_RecordNothing_When_ClientAbortsAfterResponseStarted()
    {
        using var logs = new CapturingLoggerProvider();
        var errorLog = new ListErrorLog();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await TestApp.StartAsync(
            endpoints => endpoints.MapGet("/stream", async (HttpContext context) =>
            {
                await context.Response.WriteAsync("partial", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            }),
            logs: logs,
            configure: builder => builder.Services.AddSingleton<IErrorLog>(errorLog),
            outer: async (context, next) =>
            {
                try
                {
                    await next(context);
                }
                finally
                {
                    finished.SetResult();
                }
            },
            kestrel: true);

        // No draining: disposing the unread response closes the connection at once.
        using var handler = new SocketsHttpHandler { MaxResponseDrainSize = 0 };
        using var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.First()) };

        using (var response = await client.GetAsync(
            Relative("/stream"),
            HttpCompletionOption.ResponseHeadersRead,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);

        Assert.Empty(errorLog.Errors);
        Assert.DoesNotContain(logs.Entries, e => e.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task Should_RecordNothing_When_RequestIsRejectedAfterResponseStarted()
    {
        using var logs = new CapturingLoggerProvider();
        var errorLog = new ListErrorLog();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await TestApp.StartAsync(
            endpoints => endpoints.MapGet("/stream", async (HttpContext context) =>
            {
                await context.Response.WriteAsync("partial", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                await received.Task;
                throw new BadHttpRequestException(Secret, StatusCodes.Status413PayloadTooLarge);
            }),
            logs: logs,
            configure: builder => builder.Services.AddSingleton<IErrorLog>(errorLog),
            kestrel: true);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        using var response = await client.GetAsync(
            Relative("/stream"),
            HttpCompletionOption.ResponseHeadersRead,
            TestContext.Current.CancellationToken);
        received.SetResult();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Assert.ThrowsAnyAsync<HttpRequestException>(
            () => response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        await app.StopAsync(TestContext.Current.CancellationToken);

        Assert.Empty(errorLog.Errors);
        Assert.DoesNotContain(logs.Entries, e => e.Level >= LogLevel.Error);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Should_LogInnerExceptionTypes_When_ExceptionIsAggregate()
    {
        using var logs = new CapturingLoggerProvider();
        await using var app = await TestApp.StartAsync(
            endpoints => endpoints.MapGet("/aggregate", string () => throw new AggregateException(
                Secret,
                new InvalidOperationException(Secret, new TimeoutException(Secret)),
                new ArgumentException(Secret))),
            logs: logs);
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(Relative("/aggregate"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var error = Assert.Single(logs.Entries, e => e.Level >= LogLevel.Error);
        Assert.Contains(
            $"inner: {typeof(InvalidOperationException).FullName}, {typeof(ArgumentException).FullName}, "
                + typeof(TimeoutException).FullName,
            error.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_WriteSameBodyAsExceptionHandler_When_UnexpectedProblemHelperIsUsed()
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);
        using var client = app.GetTestClient();

        using var thrown = await client.GetAsync(Relative("/throw"), TestContext.Current.CancellationToken);
        using var written = await client.GetAsync(Relative("/unexpected-helper"), TestContext.Current.CancellationToken);

        var thrownText = await thrown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var writtenText = await written.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        AssertProblem(written, writtenText, HttpStatusCode.InternalServerError, GeneralErrorCodes.Unexpected);
        Assert.Equal(thrown.Content.Headers.ContentType?.MediaType, written.Content.Headers.ContentType?.MediaType);

        using var expected = JsonDocument.Parse(thrownText);
        using var actual = JsonDocument.Parse(writtenText);
        var expectedFields = expected.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ToString());
        var actualFields = actual.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ToString());
        Assert.Equal("/throw", expectedFields["instance"]);
        Assert.Equal("/unexpected-helper", actualFields["instance"]);
        Assert.Equal(expectedFields.Keys.Order(StringComparer.Ordinal), actualFields.Keys.Order(StringComparer.Ordinal));
        foreach (var key in expectedFields.Keys.Where(k => k is not ("instance" or "traceId")))
        {
            Assert.Equal(expectedFields[key], actualFields[key]);
        }
    }

    private static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/unexpected-helper", (HttpContext context) => UnexpectedProblem.WriteAsync(context));
        endpoints.MapGet("/throw", string () => throw new InvalidOperationException(Secret));
        endpoints.MapGet("/status/{status:int}", (int status) => Results.StatusCode(status));
        endpoints.MapPost("/items", (Item item) => Results.Ok(item));
        endpoints.MapGet("/own-problem", () =>
            Result.Failure(Error.NotFound("TENANT.NOT_FOUND", "Tenant not found")).ToProblem());
    }

    private static Uri Relative(string path) => new(path, UriKind.Relative);

    private static void AssertProblem(HttpResponseMessage response, string text, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(text);
        Assert.Equal((int)status, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        Assert.StartsWith("00-", body.RootElement.GetProperty("traceId").GetString(), StringComparison.Ordinal);
    }

    private sealed record Item(string Name);

    private sealed class ListErrorLog : IErrorLog
    {
        public ConcurrentQueue<UnexpectedError> Errors { get; } = new();

        public void Record(UnexpectedError error) => Errors.Enqueue(error);
    }

    private sealed record LogEntry(string Category, LogLevel Level, string Message, Exception? Exception);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                entries.Enqueue(new LogEntry(category, logLevel, formatter(state, exception), exception));
        }
    }
}
