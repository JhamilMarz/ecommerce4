using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Platform.Web.Health;

/// <summary>
/// Opens a connection to the database of a connection string and runs <c>SELECT 1</c>. A missing or malformed
/// connection string is a failure. What a failure means (unhealthy or degraded) is set by the registration.
/// </summary>
internal sealed class DatabaseHealthCheck : IHealthCheck, IAsyncDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    // Shorter than the registration timeout: when that one fires, the health check service reports
    // Unhealthy whatever the failure status of the registration is.
    private static readonly TimeSpan _pingDeadline = TimeSpan.FromSeconds(2.5);

    private readonly NpgsqlDataSource? _dataSource;

    public DatabaseHealthCheck(IConfiguration configuration, string connectionStringName)
    {
        var connectionString = configuration.GetConnectionString(connectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString)
            {
                // Abandoned attempts must not outlive the check by much.
                Timeout = (int)Timeout.TotalSeconds,
                CommandTimeout = (int)Timeout.TotalSeconds,
            };
            _dataSource = NpgsqlDataSource.Create(builder);
        }
        catch (ArgumentException)
        {
            // Reported by every check. The message is dropped: it can quote the connection string.
        }
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_dataSource is null)
        {
            return new HealthCheckResult(
                context.Registration.FailureStatus,
                "The connection string is missing or malformed.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_pingDeadline);
        try
        {
            // Npgsql can take longer than the token allows to give up, so the wait is bounded here too.
            await PingAsync(_dataSource, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            return HealthCheckResult.Healthy();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "The database did not answer in time.");
        }
    }

    public ValueTask DisposeAsync() => _dataSource?.DisposeAsync() ?? ValueTask.CompletedTask;

    private static async Task PingAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT 1");
        await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }
}
