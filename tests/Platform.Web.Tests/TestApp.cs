using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;

namespace Platform.Web.Tests;

/// <summary>Minimal in-memory host that uses both platform entry points.</summary>
internal static class TestApp
{
    public static async Task<WebApplication> StartAsync(Action<IEndpointRouteBuilder> map, bool usePlatformWeb = true)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddPlatformWeb();

        var app = builder.Build();
        if (usePlatformWeb)
        {
            app.UsePlatformWeb();
        }

        map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
