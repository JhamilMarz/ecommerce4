using Microsoft.Extensions.DependencyInjection;

namespace Platform.Web.Tests;

public sealed class PlatformWebExtensionsTests
{
    [Fact]
    public void AddPlatformWeb_NoTimeProvider_RegistersSystem()
    {
        var services = new ServiceCollection();

        services.AddPlatformWeb();

        using var provider = services.BuildServiceProvider();
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void AddPlatformWeb_TimeProviderRegistered_KeepsIt()
    {
        var existing = new FixedTimeProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(existing);

        services.AddPlatformWeb();

        using var provider = services.BuildServiceProvider();
        Assert.Same(existing, provider.GetRequiredService<TimeProvider>());
        Assert.Single(services, d => d.ServiceType == typeof(TimeProvider));
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }
}
