using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Testing;
using Platform.Web;

namespace Platform.Auth.Tests;

/// <summary>In-memory host with both platform entry points, the auth entry points and a few endpoints.</summary>
internal static class AuthTestApp
{
    public const string Authority = "https://fake-issuer.test/realms/platform";

    /// <summary>No authorization metadata: protected by the fallback policy.</summary>
    public const string ClaimsPath = "/claims";

    public const string AnonymousPath = "/anonymous";

    /// <summary>Requires a claim no test token has: an authenticated call is forbidden.</summary>
    public const string ForbiddenPath = "/forbidden";

    public static WebApplicationBuilder CreateBuilder(
        string environment = "Production",
        string? authority = Authority,
        string? audience = FakeJwtIssuer.Audience)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Platform:Auth:Authority"] = authority,
            ["Platform:Auth:Audience"] = audience,
        });

        builder.Services.AddPlatformWeb();
        builder.Services.AddPlatformAuth();
        return builder;
    }

    public static async Task<WebApplication> StartAsync(FakeJwtIssuer issuer, ILoggerProvider? logs = null)
    {
        var builder = CreateBuilder();
        if (logs is not null)
        {
            builder.Logging.AddProvider(logs);
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
        }

        builder.Services.TrustFakeJwtIssuer(issuer);
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("never", policy => policy.RequireClaim("claim-no-token-has"));

        var app = builder.Build();
        app.UsePlatformWeb();
        app.UsePlatformAuth();

        app.MapGet(ClaimsPath, static (ClaimsPrincipal user) => TypedResults.Ok(
            user.Claims.Select(claim => new ClaimDto(claim.Type, claim.Value)).ToArray()));
        app.MapGet(AnonymousPath, static () => TypedResults.Ok("anonymous")).AllowAnonymous();
        app.MapGet(ForbiddenPath, static () => TypedResults.Ok("never")).RequireAuthorization("never");

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    internal sealed record ClaimDto(string Type, string Value);
}
