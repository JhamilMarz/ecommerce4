using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;

namespace Platform.Web.Tests;

/// <summary>Minimal host that uses both platform entry points, in memory unless a real Kestrel is asked for.</summary>
internal static class TestApp
{
    public static async Task<WebApplication> StartAsync(
        Action<IEndpointRouteBuilder> map,
        bool usePlatformWeb = true,
        string environment = "Production",
        ILoggerProvider? logs = null,
        Func<HttpContext, RequestDelegate, Task>? outer = null,
        Action<WebApplicationBuilder>? configure = null,
        bool kestrel = false)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        if (kestrel)
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        }
        else
        {
            builder.WebHost.UseTestServer();
        }

        builder.Logging.ClearProviders();
        if (logs is not null)
        {
            builder.Logging.AddProvider(logs);
        }

        builder.Services.AddPlatformWeb();
        configure?.Invoke(builder);

        var app = builder.Build();
        if (outer is not null)
        {
            app.Use(outer);
        }

        if (usePlatformWeb)
        {
            app.UsePlatformWeb();
        }

        map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
