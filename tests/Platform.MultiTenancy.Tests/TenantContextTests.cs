using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Testing;
using Platform.Web;

namespace Platform.MultiTenancy.Tests;

public sealed class TenantContextTests
{
    private const string TenantPath = "/tenant";
    private const string SetTenantPath = "/set-tenant";

    private static readonly TenantInfo _acme = new(Guid.NewGuid(), "acme");
    private static readonly TenantInfo _globex = new(Guid.NewGuid(), "globex");

    [Fact]
    public async Task Tenant_TenantToken_GivesIdKeyAndSchema()
    {
        using var issuer = new FakeJwtIssuer();
        await using var app = await StartAsync(issuer);
        var token = issuer.CreateTenantUserToken(Guid.NewGuid(), _acme.Key, _acme.Id);

        var tenant = await GetTenantAsync(app, token);

        Assert.Equal(new TenantDto(_acme.Id, "acme", "t_acme"), tenant);
    }

    [Fact]
    public async Task Tenant_PlatformAdminToken_IsEmpty()
    {
        using var issuer = new FakeJwtIssuer();
        await using var app = await StartAsync(issuer);

        var tenant = await GetTenantAsync(app, issuer.CreatePlatformAdminToken(Guid.NewGuid()));

        Assert.Equal(TenantDto.Empty, tenant);
    }

    [Fact]
    public async Task Tenant_Anonymous_IsEmpty()
    {
        using var issuer = new FakeJwtIssuer();
        await using var app = await StartAsync(issuer);

        var tenant = await GetTenantAsync(app, token: null);

        Assert.Equal(TenantDto.Empty, tenant);
    }

    [Fact]
    public async Task SetTenant_OtherTenantThanToken_Throws()
    {
        using var issuer = new FakeJwtIssuer();
        await using var app = await StartAsync(issuer);
        var token = issuer.CreateTenantUserToken(Guid.NewGuid(), _acme.Key, _acme.Id);

        using var response = await SendAsync(app, SetTenantPath, token);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task CreateTenantScope_NoHttpContext_SetsTenant()
    {
        await using var services = BuildBackgroundServices(withAuth: true);

        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(_acme);

        Assert.Equal(_acme, scope.ServiceProvider.GetRequiredService<ITenantContext>().Tenant);
        Assert.False(scope.ServiceProvider.GetRequiredService<ICurrentUser>().IsAuthenticated);
    }

    [Fact]
    public async Task CreateTenantScope_EachScopeKeepsItsTenant()
    {
        await using var services = BuildBackgroundServices(withAuth: false);
        var scopes = services.GetRequiredService<IServiceScopeFactory>();

        await using var first = scopes.CreateTenantScope(_acme);
        await using var second = scopes.CreateTenantScope(_globex);

        Assert.Equal(_acme, first.ServiceProvider.GetRequiredService<ITenantContext>().Tenant);
        Assert.Equal(_globex, second.ServiceProvider.GetRequiredService<ITenantContext>().Tenant);
    }

    [Fact]
    public async Task Tenant_NewScopeWithoutTenant_IsEmpty()
    {
        await using var services = BuildBackgroundServices(withAuth: false);
        await using var scope = services.CreateAsyncScope();

        Assert.Null(scope.ServiceProvider.GetRequiredService<ITenantContext>().Tenant);
    }

    [Fact]
    public async Task SetTenant_SameTenantAgain_Keeps()
    {
        await using var services = BuildBackgroundServices(withAuth: false);
        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(_acme);
        var context = scope.ServiceProvider.GetRequiredService<ITenantContext>();

        context.SetTenant(new TenantInfo(_acme.Id, _acme.Key));

        Assert.Equal(_acme, context.Tenant);
    }

    [Fact]
    public async Task SetTenant_OtherTenantInSameScope_Throws()
    {
        await using var services = BuildBackgroundServices(withAuth: false);
        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(_acme);
        var context = scope.ServiceProvider.GetRequiredService<ITenantContext>();

        Assert.Throws<InvalidOperationException>(() => context.SetTenant(_globex));
        Assert.Equal(_acme, context.Tenant);
    }

    [Fact]
    public async Task SetTenant_Null_Throws()
    {
        await using var services = BuildBackgroundServices(withAuth: false);
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ITenantContext>();

        Assert.Throws<ArgumentNullException>(() => context.SetTenant(null!));
    }

    [Fact]
    public void Extensions_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => MultiTenancyExtensions.AddPlatformMultiTenancy(null!));
        Assert.Throws<ArgumentNullException>(() => MultiTenancyExtensions.CreateTenantScope(null!, _acme));
        using var services = new ServiceCollection().BuildServiceProvider();
        Assert.Throws<ArgumentNullException>(
            () => services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(null!));
    }

    [Fact]
    public void CreateTenantScope_WithoutRegistration_Throws()
    {
        using var services = new ServiceCollection().BuildServiceProvider();

        Assert.Throws<InvalidOperationException>(
            () => services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(_acme));
    }

    private static ServiceProvider BuildBackgroundServices(bool withAuth)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (withAuth)
        {
            services.AddPlatformAuth();
        }

        services.AddPlatformMultiTenancy();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task<WebApplication> StartAsync(FakeJwtIssuer issuer)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Platform:Auth:Authority"] = "https://fake-issuer.test/realms/platform",
            ["Platform:Auth:Audience"] = FakeJwtIssuer.Audience,
        });
        builder.Services.AddPlatformWeb();
        builder.Services.AddPlatformAuth();
        builder.Services.AddPlatformMultiTenancy();
        builder.Services.TrustFakeJwtIssuer(issuer);

        var app = builder.Build();
        app.UsePlatformWeb();
        app.UsePlatformAuth();
        app.MapGet(TenantPath, static (ITenantContext context) => TypedResults.Ok(TenantDto.From(context.Tenant)))
            .AllowAnonymous();
        app.MapGet(SetTenantPath, static (ITenantContext context) =>
        {
            context.SetTenant(_globex);
            return TypedResults.Ok();
        });

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static async Task<TenantDto?> GetTenantAsync(WebApplication app, string? token)
    {
        using var response = await SendAsync(app, TenantPath, token);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<TenantDto>(TestContext.Current.CancellationToken);
    }

    private static async Task<HttpResponseMessage> SendAsync(WebApplication app, string path, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);
    }

    internal sealed record TenantDto(Guid Id, string? Key, string? Schema)
    {
        public static readonly TenantDto Empty = new(Guid.Empty, null, null);

        public static TenantDto From(TenantInfo? tenant) =>
            tenant is null ? Empty : new TenantDto(tenant.Id, tenant.Key, tenant.Schema);
    }
}
