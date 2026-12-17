using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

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

    [Fact]
    public void Should_RegisterPlatformWebServices_When_HostStarts()
    {
        Assert.Same(TimeProvider.System, factory.Services.GetRequiredService<TimeProvider>());
        Assert.NotNull(factory.Services.GetService<IProblemDetailsService>());
    }
}
