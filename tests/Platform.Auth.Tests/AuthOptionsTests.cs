using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Platform.Testing;

namespace Platform.Auth.Tests;

public sealed class AuthOptionsTests
{
    [Theory]
    [InlineData(null, FakeJwtIssuer.Audience, "Platform:Auth:Authority")]
    [InlineData("", FakeJwtIssuer.Audience, "Platform:Auth:Authority")]
    [InlineData("not a url", FakeJwtIssuer.Audience, "Platform:Auth:Authority")]
    [InlineData("ftp://fake-issuer.test/realms/platform", FakeJwtIssuer.Audience, "Platform:Auth:Authority")]
    [InlineData("http://fake-issuer.test/realms/platform", FakeJwtIssuer.Audience, "Platform:Auth:Authority")]
    [InlineData(AuthTestApp.Authority, null, "Platform:Auth:Audience")]
    [InlineData(AuthTestApp.Authority, " ", "Platform:Auth:Audience")]
    public async Task Should_FailStartupNamingTheKey_When_OptionIsMissingOrInvalid(
        string? authority,
        string? audience,
        string key)
    {
        await using var app = AuthTestApp.CreateBuilder("Production", authority, audience).Build();

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => app.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains(key, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_AllowHttpAuthority_When_EnvironmentIsDevelopment()
    {
        await using var app = AuthTestApp.CreateBuilder("Development", "http://localhost:8080/realms/platform").Build();

        await app.StartAsync(TestContext.Current.CancellationToken);

        var options = Bearer(app.Services);
        Assert.False(options.RequireHttpsMetadata);
        Assert.Equal("http://localhost:8080/realms/platform", options.Authority);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Should_ConfigureBearerFromOptions_When_EnvironmentIsProduction()
    {
        await using var app = AuthTestApp.CreateBuilder().Build();

        await app.StartAsync(TestContext.Current.CancellationToken);

        var options = Bearer(app.Services);
        Assert.Equal(AuthTestApp.Authority, options.Authority);
        Assert.Equal(FakeJwtIssuer.Audience, options.Audience);
        Assert.True(options.RequireHttpsMetadata);
        Assert.False(options.MapInboundClaims);
        Assert.Equal(TimeSpan.FromSeconds(30), options.TokenValidationParameters.ClockSkew);
        Assert.Equal("sub", options.TokenValidationParameters.NameClaimType);
        Assert.Equal([SecurityAlgorithms.RsaSha256], options.TokenValidationParameters.ValidAlgorithms);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Should_LeaveOtherSchemesAlone_When_Configuring()
    {
        using var services = AuthTestApp.CreateBuilder().Services.BuildServiceProvider();
        var monitor = services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();

        var other = monitor.Get("other");

        Assert.Null(other.Authority);
        Assert.True(other.MapInboundClaims);
    }

    private static JwtBearerOptions Bearer(IServiceProvider services) =>
        services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
}
