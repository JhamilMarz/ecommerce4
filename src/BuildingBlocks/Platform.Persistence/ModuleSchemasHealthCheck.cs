using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.Persistence;

/// <summary>State of the startup migration of one module schema.</summary>
internal interface IModuleSchemaStatus
{
    string Schema { get; }

    bool IsMigrated { get; }
}

/// <summary>
/// Ready when every module schema is migrated. Reads memory only, so it never waits for the database and always
/// answers within the timeout of its registration.
/// </summary>
internal sealed class ModuleSchemasHealthCheck(IEnumerable<IModuleSchemaStatus> statuses) : IHealthCheck
{
    public const string Name = "module-schemas";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var pending = statuses.Where(status => !status.IsMigrated).Select(status => status.Schema).ToList();
        return Task.FromResult(pending.Count == 0
            ? HealthCheckResult.Healthy()
            : new HealthCheckResult(
                context.Registration.FailureStatus,
                "Module schemas not migrated yet: " + string.Join(", ", pending)));
    }
}
