using Npgsql;

namespace Platform.Web.ErrorLog;

/// <summary>
/// The <c>diagnostics.error_log</c> table (see docs/errors.md). Every service creates it at startup, because
/// the Docker init scripts run only on an empty volume and every service writes to it.
/// </summary>
internal static class ErrorLogSchema
{
    // The transaction-level advisory lock serializes services that start together: CREATE ... IF NOT EXISTS
    // alone can still fail with a unique violation when two sessions run it at the same time. Any fixed key
    // works; it only has to be the same in every service and never be reused for another lock.
    private const string Sql = """
        SELECT pg_advisory_xact_lock(7310034283826852975);
        CREATE SCHEMA IF NOT EXISTS diagnostics;
        CREATE TABLE IF NOT EXISTS diagnostics.error_log (
            id uuid PRIMARY KEY,
            occurred_at timestamptz NOT NULL,
            service text NOT NULL,
            trace_id text NOT NULL,
            tenant_id uuid NULL,
            user_id uuid NULL,
            code text NOT NULL,
            method text NULL,
            path text NULL,
            exception_type text NOT NULL,
            message text NOT NULL,
            stack_trace text NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_error_log_trace_id ON diagnostics.error_log (trace_id);
        CREATE INDEX IF NOT EXISTS ix_error_log_occurred_at ON diagnostics.error_log (occurred_at);
        """;

    /// <summary>Creates the schema, the table and its indexes when missing. Safe to run in parallel.</summary>
    public static async Task EnsureCreatedAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var command = new NpgsqlCommand(Sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
