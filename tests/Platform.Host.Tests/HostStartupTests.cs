using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Platform.Host.Tests;

public sealed class HostStartupTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Should_ReturnNotFound_When_RouteIsUnknown()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            new Uri("/unknown-route", UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
