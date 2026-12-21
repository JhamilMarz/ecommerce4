using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Web.ErrorLog;

/// <summary>
/// Creates the error log table at startup without delaying it. When the connection string is missing or the
/// database is down it only logs a warning: the service keeps running, and the store creates the table on
/// its next write once the database is back.
/// </summary>
internal sealed partial class ErrorLogSchemaInitializer(
    IErrorLogStore store,
    ILogger<ErrorLogSchemaInitializer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Another store (tests, a future host) owns its own storage.
        if (store is not PostgresErrorLogStore postgres)
        {
            return;
        }

        if (!postgres.IsConfigured)
        {
            LogNotConfigured(logger, PostgresErrorLogStore.ConnectionStringName);
            return;
        }

        try
        {
            await postgres.EnsureSchemaAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping before the database answered.
        }
#pragma warning disable CA1031 // Any failure leaves the service running; the store retries on its next write.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogUnavailable(logger, exception);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Connection string {ConnectionStringName} is missing, unexpected errors are not stored")]
    private static partial void LogNotConfigured(ILogger logger, string connectionStringName);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Error log database unavailable at startup, the table will be created on the next write")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}
