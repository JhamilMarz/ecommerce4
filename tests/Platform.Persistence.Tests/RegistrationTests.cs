using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.Persistence.Tests;

public sealed class RegistrationTests
{
    private static readonly IConfiguration _configuration = new ConfigurationBuilder().Build();

    [Theory]
    [InlineData("Tenants")]
    [InlineData("1tenants")]
    [InlineData("ten-ants")]
    [InlineData("")]
    [InlineData("a_schema_name_that_is_far_too_long_for_a_postgresql_identifier_x")]
    public void AddModuleDbContext_SchemaNotSnakeCase_Throws(string schema) =>
        Assert.Throws<ArgumentException>(() =>
            new ServiceCollection().AddModuleDbContext<AlphaDbContext>(_configuration, schema));

    [Fact]
    public void AddModuleDbContext_SameContextTwice_Throws()
    {
        var services = new ServiceCollection().AddModuleDbContext<AlphaDbContext>(_configuration, "alpha");
        Assert.Throws<InvalidOperationException>(() => services.AddModuleDbContext<AlphaDbContext>(_configuration, "other"));
    }

    [Fact]
    public void AddModuleDbContext_SameSchemaTwice_Throws()
    {
        var services = new ServiceCollection().AddModuleDbContext<AlphaDbContext>(_configuration, "alpha");
        Assert.Throws<InvalidOperationException>(() => services.AddModuleDbContext<BetaDbContext>(_configuration, "alpha"));
    }

    [Fact]
    public void AddModuleDbContext_TwoModules_RegisterOneReadyCheck()
    {
        var services = new ServiceCollection()
            .AddModuleDbContext<AlphaDbContext>(_configuration, "alpha")
            .AddModuleDbContext<BetaDbContext>(_configuration, "beta");
        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>().Value.Registrations);
        Assert.Equal(ModuleSchemasHealthCheck.Name, registration.Name);
        Assert.Contains("ready", registration.Tags);
        Assert.Equal(HealthStatus.Unhealthy, registration.FailureStatus);
        Assert.Equal(ModuleSchemasHealthCheck.Timeout, registration.Timeout);
    }

    [Fact]
    public void DesignTimeFactory_BuildsTheContextWithoutConnectionString()
    {
        using var context = new AlphaDbContextFactory().CreateDbContext([]);

        Assert.True(context.Database.IsNpgsql());
        Assert.Null(context.Database.GetConnectionString());
        Assert.Equal([AlphaDbContext.CreateItemsId, AlphaDbContext.AddLabelsId], context.Database.GetMigrations());
    }

    [Fact]
    public async Task HealthCheck_OneSchemaPending_FailsWithItsName()
    {
        var check = new ModuleSchemasHealthCheck([new Status("alpha", true), new Status("beta", false)]);

        var result = await check.CheckHealthAsync(Context(check), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("beta", result.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("alpha", result.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthCheck_AllMigrated_IsHealthy()
    {
        var check = new ModuleSchemasHealthCheck([new Status("alpha", true), new Status("beta", true)]);

        var result = await check.CheckHealthAsync(Context(check), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    private static HealthCheckContext Context(IHealthCheck check) => new()
    {
        Registration = new HealthCheckRegistration("module-schemas", check, HealthStatus.Unhealthy, null),
    };

    private sealed record Status(string Schema, bool IsMigrated) : IModuleSchemaStatus;
}
