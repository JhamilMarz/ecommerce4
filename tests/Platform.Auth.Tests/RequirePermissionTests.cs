using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Testing;
using Platform.Web;

namespace Platform.Auth.Tests;

public sealed class RequirePermissionTests : IDisposable
{
    private const string Read = "products.items.read";
    private const string Write = "products.items.write";

    private static readonly Guid _tenantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid _readerRole = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _writerRole = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid _bothRole = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly FakeJwtIssuer _issuer = new();

    [Fact]
    public async Task Should_Return401_When_NoToken()
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, "/read", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Should_Return200_When_UserHasPermission()
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, "/read", TenantToken(_readerRole));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Should_Return403_When_UserLacksPermission()
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, "/read", TenantToken(_writerRole));

        await AssertForbiddenAsync(response);
    }

    [Fact]
    public async Task Should_Return403_When_UserHasNoTenant()
    {
        await using var app = await StartAsync();
        var token = _issuer.CreateToken(new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString() });

        using var response = await AuthenticationTests.SendAsync(app, "/read", token);

        await AssertForbiddenAsync(response);
    }

    [Fact]
    public async Task Should_RequireAll_When_SeveralPermissionsOnOneEndpoint()
    {
        await using var app = await StartAsync();

        using var both = await AuthenticationTests.SendAsync(app, "/both", TenantToken(_bothRole));
        using var onlyRead = await AuthenticationTests.SendAsync(app, "/both", TenantToken(_readerRole));
        using var onlyWrite = await AuthenticationTests.SendAsync(app, "/both", TenantToken(_writerRole));

        Assert.Equal(HttpStatusCode.OK, both.StatusCode);
        await AssertForbiddenAsync(onlyRead);
        await AssertForbiddenAsync(onlyWrite);
    }

    [Fact]
    public async Task Should_ApplyToGroup_When_DeclaredOnGroup()
    {
        await using var app = await StartAsync();

        using var allowed = await AuthenticationTests.SendAsync(app, "/group/item", TenantToken(_readerRole));
        using var denied = await AuthenticationTests.SendAsync(app, "/group/item", TenantToken(_writerRole));
        using var adminOk = await AuthenticationTests.SendAsync(app, "/admin-group/item", AdminToken());
        using var adminDenied = await AuthenticationTests.SendAsync(app, "/admin-group/item", TenantToken(_readerRole));

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        await AssertForbiddenAsync(denied);
        Assert.Equal(HttpStatusCode.OK, adminOk.StatusCode);
        await AssertForbiddenAsync(adminDenied);
    }

    [Fact]
    public async Task Should_AllowPlatformAdmin_When_EndpointRequiresPlatformAdmin()
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, "/admin", AdminToken());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Should_Return403_When_TenantUserCallsPlatformAdminEndpoint()
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, "/admin", TenantToken(_bothRole));

        await AssertForbiddenAsync(response);
    }

    [Fact]
    public async Task Should_Return401_When_PlatformAdminEndpointHasNoToken()
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, "/admin", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Should_Return403_When_PlatformAdminCallsPermissionEndpoint()
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, "/read", AdminToken());

        await AssertForbiddenAsync(response);
    }

    [Theory]
    [InlineData("")]
    [InlineData("products.items")]
    [InlineData("Products.items.read")]
    [InlineData("products.items.read.all")]
    public async Task Should_Throw_When_PermissionNameIsInvalidAtMapTime(string permission)
    {
        var builder = AuthTestApp.CreateBuilder();
        await using var app = builder.Build();

        Assert.Throws<ArgumentException>(() => app.MapGet("/x", static () => "x").RequirePermission(permission));
        Assert.Throws<ArgumentException>(() => app.MapGroup("/g").RequirePermission(permission));
    }

    [Fact]
    public async Task Should_Throw_When_PermissionIsNull()
    {
        var builder = AuthTestApp.CreateBuilder();
        await using var app = builder.Build();

        Assert.Throws<ArgumentNullException>(() => app.MapGet("/x", static () => "x").RequirePermission(null!));
    }

    public void Dispose() => _issuer.Dispose();

    private string TenantToken(Guid roleId) =>
        _issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", _tenantId, [roleId]);

    private string AdminToken() => _issuer.CreatePlatformAdminToken(Guid.NewGuid());

    private static async Task AssertForbiddenAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("GENERAL.FORBIDDEN", body, StringComparison.Ordinal);
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = AuthTestApp.CreateBuilder();
        builder.Services.TrustFakeJwtIssuer(_issuer);
        builder.Services.AddSingleton<IPermissionSource, StaticSource>();

        var app = builder.Build();
        app.UsePlatformWeb();
        app.UsePlatformAuth();

        app.MapGet("/read", static () => TypedResults.Ok("ok")).RequirePermission(Read);
        app.MapGet("/both", static () => TypedResults.Ok("ok")).RequirePermission(Read).RequirePermission(Write);
        app.MapGet("/admin", static () => TypedResults.Ok("ok")).RequirePlatformAdmin();
        app.MapGroup("/group").RequirePermission(Read).MapGet("/item", static () => TypedResults.Ok("ok"));
        app.MapGroup("/admin-group").RequirePlatformAdmin().MapGet("/item", static () => TypedResults.Ok("ok"));

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private sealed class StaticSource : IPermissionSource
    {
        public Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> GetRolePermissionsAsync(
            Guid tenantId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlySet<string>>>(
                new Dictionary<Guid, IReadOnlySet<string>>
                {
                    [_readerRole] = new HashSet<string> { Read },
                    [_writerRole] = new HashSet<string> { Write },
                    [_bothRole] = new HashSet<string> { Read, Write },
                });
    }
}
