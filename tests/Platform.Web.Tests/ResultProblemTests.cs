using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Platform.SharedKernel.Results;
using Platform.Web.Problems;

namespace Platform.Web.Tests;

public sealed partial class ResultProblemTests
{
    public static TheoryData<string, HttpStatusCode> StatusByType => new()
    {
        { "validation", HttpStatusCode.BadRequest },
        { "unauthorized", HttpStatusCode.Unauthorized },
        { "forbidden", HttpStatusCode.Forbidden },
        { "not-found", HttpStatusCode.NotFound },
        { "conflict", HttpStatusCode.Conflict },
        { "business-rule", HttpStatusCode.UnprocessableEntity },
        { "unexpected", HttpStatusCode.InternalServerError },
    };

    [Theory]
    [MemberData(nameof(StatusByType))]
    public async Task Should_ReturnStatusOfErrorType_When_ResultFails(string type, HttpStatusCode expected)
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);

        using var response = await GetAsync(app, $"/fail/{type}");

        Assert.Equal(expected, response.StatusCode);
        using var body = await ReadJsonAsync(response);
        Assert.Equal((int)expected, body.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Should_ReturnProblemDetails_When_ResultFails()
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);

        using var response = await GetAsync(app, "/fail/conflict");

        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;
        Assert.Equal("https://errors.platform.local/tenant/key-taken", root.GetProperty("type").GetString());
        Assert.Equal("Tenant key taken", root.GetProperty("title").GetString());
        Assert.Equal(409, root.GetProperty("status").GetInt32());
        Assert.Equal("/fail/conflict", root.GetProperty("instance").GetString());
        Assert.Equal("TENANT.KEY_TAKEN", root.GetProperty("code").GetString());
        Assert.Matches(W3CTraceId(), root.GetProperty("traceId").GetString());
        Assert.False(root.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task Should_ReturnProblemDetails_When_GenericResultFails()
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);

        using var response = await GetAsync(app, "/fail-generic");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var body = await ReadJsonAsync(response);
        Assert.Equal("TENANT.NOT_FOUND", body.RootElement.GetProperty("code").GetString());
        Assert.Equal("https://errors.platform.local/tenant/not-found", body.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Should_IncludeErrors_When_ErrorIsValidationError()
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);

        using var response = await GetAsync(app, "/fail-validation");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;
        Assert.Equal(GeneralErrorCodes.Validation, root.GetProperty("code").GetString());
        Assert.Equal("https://errors.platform.local/general/validation", root.GetProperty("type").GetString());
        var name = root.GetProperty("errors").GetProperty("name");
        Assert.Equal(ValidationErrorCodes.Required, Assert.Single(name.EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Should_OmitErrors_When_ValidationTypeIsNotValidationError()
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);

        using var response = await GetAsync(app, "/fail/validation");

        using var body = await ReadJsonAsync(response);
        Assert.False(body.RootElement.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task Should_ReturnDistinctW3CTraceIds_When_RequestsDiffer()
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);

        using var first = await ReadJsonAsync(await GetAsync(app, "/fail/conflict"));
        using var second = await ReadJsonAsync(await GetAsync(app, "/fail/conflict"));

        var firstId = first.RootElement.GetProperty("traceId").GetString();
        var secondId = second.RootElement.GetProperty("traceId").GetString();
        Assert.Matches(W3CTraceId(), firstId);
        Assert.Matches(W3CTraceId(), secondId);
        Assert.NotEqual(firstId, secondId);
    }

    [Fact]
    public async Task Should_ReturnW3CTraceId_When_PipelineHasNoPlatformMiddleware()
    {
        await using var app = await TestApp.StartAsync(MapEndpoints, usePlatformWeb: false);

        using var body = await ReadJsonAsync(await GetAsync(app, "/fail/conflict"));

        Assert.Matches(W3CTraceId(), body.RootElement.GetProperty("traceId").GetString());
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("application/xml")]
    public async Task Should_ReturnFullProblemDetails_When_AcceptExcludesJson(string accept)
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/fail/conflict", UriKind.Relative));
        request.Headers.Accept.ParseAdd(accept);

        using var body = await ReadJsonAsync(
            await client.SendAsync(request, TestContext.Current.CancellationToken),
            expectedContentType: "application/problem+json");

        var root = body.RootElement;
        Assert.Equal("/fail/conflict", root.GetProperty("instance").GetString());
        Assert.Equal("TENANT.KEY_TAKEN", root.GetProperty("code").GetString());
        Assert.Matches(W3CTraceId(), root.GetProperty("traceId").GetString());
    }

    [Fact]
    public void ToProblem_SuccessfulResult_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Result.Success().ToProblem());
    }

    private static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/fail/{type}", (string type) => Result.Failure(ErrorFor(type)).ToProblem());
        endpoints.MapGet("/fail-generic", () =>
            Result.Failure<int>(Error.NotFound("TENANT.NOT_FOUND", "Tenant not found")).ToProblem());
        endpoints.MapGet("/fail-validation", () =>
        {
            var errors = new Dictionary<string, IReadOnlyList<string>>
            {
                ["name"] = [ValidationErrorCodes.Required],
            };
            return Result.Failure(new ValidationError(errors)).ToProblem();
        });
    }

    private static Error ErrorFor(string type) => type switch
    {
        "validation" => Error.Validation("TENANT.INVALID", "Tenant invalid"),
        "unauthorized" => Error.Unauthorized("GENERAL.UNAUTHORIZED", "Unauthorized"),
        "forbidden" => Error.Forbidden("GENERAL.FORBIDDEN", "Forbidden"),
        "not-found" => Error.NotFound("TENANT.NOT_FOUND", "Tenant not found"),
        "conflict" => Error.Conflict("TENANT.KEY_TAKEN", "Tenant key taken"),
        "business-rule" => Error.BusinessRule("TENANT.SUSPENDED", "Tenant suspended"),
        _ => new UnexpectedError(),
    };

    private static async Task<HttpResponseMessage> GetAsync(WebApplication app, string path)
    {
        using var client = app.GetTestClient();
        return await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, string? expectedContentType = null)
    {
        using (response)
        {
            if (expectedContentType is not null)
            {
                Assert.Equal(expectedContentType, response.Content.Headers.ContentType?.MediaType);
            }

            var stream = await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
        }
    }

    [GeneratedRegex("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$")]
    private static partial Regex W3CTraceId();

    private sealed record UnexpectedError() : Error("GENERAL.UNEXPECTED", "Unexpected", ErrorType.Unexpected);
}
