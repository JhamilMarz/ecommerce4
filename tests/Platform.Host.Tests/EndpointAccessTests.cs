using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Auth;

namespace Platform.Host.Tests;

public sealed class EndpointAccessTests(HostFactory factory)
    : IClassFixture<HostFactory>
{
    /// <summary>
    /// Routes that are anonymous or open to any signed-in user, each with its reason.
    /// Adding one is a security decision: every other route declares its access.
    /// </summary>
    private static readonly Dictionary<string, string> _openRoutes = new(StringComparer.Ordinal)
    {
        ["ANY /health/live"] = "Anonymous: liveness probe of the container, which has no token.",
        ["ANY /health/ready"] = "Anonymous: readiness probe of the container, which has no token.",
    };

    [Fact]
    public void Should_DeclareAccess_When_RouteIsNotListedAsOpen()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        var undeclared = EndpointAccessCheck.UndeclaredRoutes(endpoints);

        var missing = undeclared.Where(route => !_openRoutes.ContainsKey(route)).ToList();
        Assert.True(
            missing.Count == 0,
            "Routes without .RequirePermission(...) or .RequirePlatformAdmin(): " + string.Join(", ", missing));
        // A listed route that no longer needs the exception must leave the list. This also fails if no route was read.
        Assert.Empty(_openRoutes.Keys.Except(undeclared, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Should_FindRoute_When_EndpointDoesNotDeclareAccess()
    {
        await using var app = WebApplication.CreateBuilder().Build();
        app.MapGet("/fallback-only", () => "x");
        app.MapPost("/bare-authorization", () => "x").RequireAuthorization();
        app.MapGet("/anonymous-with-permission", () => "x").RequirePermission("a.b.c").AllowAnonymous();
        app.MapGet("/permission", () => "x").RequirePermission("a.b.c");
        app.MapGet("/platform-admin", () => "x").RequirePlatformAdmin();
        var group = app.MapGroup("/group").RequirePlatformAdmin();
        group.MapDelete("/item", () => "x");

        var undeclared = EndpointAccessCheck.UndeclaredRoutes(
            ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints));

        Assert.Equal(
            ["GET /anonymous-with-permission", "GET /fallback-only", "POST /bare-authorization"],
            undeclared);
    }
}
