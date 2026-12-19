using System.Net;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Platform.SharedKernel.Results;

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
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains(GeneralErrorCodes.NotFound, body, StringComparison.Ordinal);
    }

    [Fact]
    public void Should_RegisterPlatformWebServices_When_HostStarts()
    {
        Assert.Same(TimeProvider.System, factory.Services.GetRequiredService<TimeProvider>());
        Assert.NotNull(factory.Services.GetService<IProblemDetailsService>());
    }

    [Fact]
    public void Should_ResolveMediator_When_HostStarts()
    {
        using var scope = factory.Services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<ISender>());
    }
}
