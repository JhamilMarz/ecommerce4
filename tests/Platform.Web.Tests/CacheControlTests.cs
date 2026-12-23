using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;

namespace Platform.Web.Tests;

public sealed class CacheControlTests
{
    [Theory]
    [InlineData("/ok", HttpStatusCode.OK)]
    [InlineData("/own-header", HttpStatusCode.OK)]
    [InlineData("/status/401", HttpStatusCode.Unauthorized)]
    [InlineData("/status/403", HttpStatusCode.Forbidden)]
    [InlineData("/unknown", HttpStatusCode.NotFound)]
    [InlineData("/status/422", HttpStatusCode.UnprocessableEntity)]
    [InlineData("/throw", HttpStatusCode.InternalServerError)]
    [InlineData("/health/live", HttpStatusCode.OK)]
    [InlineData("/health/ready", HttpStatusCode.OK)]
    public async Task Should_SendNoStore_When_Responding(string path, HttpStatusCode status)
    {
        await using var app = await TestApp.StartAsync(MapEndpoints);
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(
            new Uri(path, UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.CacheControl?.Public);
    }

    private static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/ok", () => Results.Ok("value"));
        endpoints.MapGet("/own-header", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "public, max-age=60";
            return Results.Ok("value");
        });
        endpoints.MapGet("/status/{status:int}", (int status) => Results.StatusCode(status));
        endpoints.MapGet("/throw", string () => throw new InvalidOperationException("boom"));
    }
}
