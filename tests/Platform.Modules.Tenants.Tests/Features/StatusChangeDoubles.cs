using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Organizations;

namespace Platform.Modules.Tenants.Tests.Features;

/// <summary>Records the calls to enable or disable an organization.</summary>
internal sealed class EnablementOrganizations : ITenantOrganizations
{
    public List<(Guid Id, bool Enabled)> Calls { get; } = [];

    /// <summary>State of the organization: applied before <see cref="OnSetEnabled"/>, like a slow response.</summary>
    public bool? Enabled { get; private set; }

    public Func<Task> OnSetEnabled { get; set; } = () => Task.CompletedTask;

    public Task<Guid> EnsureAsync(string key, string name, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public async Task SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken)
    {
        Calls.Add((id, enabled));
        Enabled = enabled;
        await OnSetEnabled();
    }
}

internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception)));
}

internal static class StoredTenants
{
    public static async Task<Guid> AddAsync(TenantsDatabase database, string key, TenantStatus status)
    {
        var tenant = TenantTests.Create(key: key);
        if (status == TenantStatus.Suspended)
        {
            tenant.Suspend();
        }

        await using var scope = database.CreateScope();
        var db = TenantsDatabase.Context(scope);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return tenant.Id;
    }

    public static async Task<TenantStatus> StatusAsync(TenantsDatabase database, Guid id)
    {
        await using var scope = database.CreateScope();

        return await TenantsDatabase.Context(scope).Tenants
            .Where(tenant => tenant.Id == id)
            .Select(tenant => tenant.Status)
            .SingleAsync(TestContext.Current.CancellationToken);
    }
}
