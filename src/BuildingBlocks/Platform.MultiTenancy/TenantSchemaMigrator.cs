using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Platform.MultiTenancy;

/// <summary>
/// Singleton. Works on the connection of the tenant DbContext (search path = tenant schema), so the tables and
/// <c>__EFMigrationsHistory</c> land in the tenant schema; the version table is always schema-qualified.
/// </summary>
internal sealed partial class TenantSchemaMigrator(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<TenantSchemaMigrator> logger) : ITenantSchemaMigrator
{
    /// <summary>First key of the two-key advisory lock of a schema; the second key is the hash of the schema name.
    /// Two-key locks never collide with the one-key (bigint) locks of other code.
    /// <c>hashtext</c> is 32 bits, so two different schemas can share a lock key. The effect is only extra waiting:
    /// their migrations run one after the other instead of in parallel; correctness does not depend on the key.</summary>
    internal const int SchemaLockNamespace = 1414745393;

    // Transaction-level lock: CREATE ... IF NOT EXISTS alone can fail with a unique violation when two sessions run
    // it at the same time (one per tenant schema being migrated). The key is used only for this table.
    internal const string CreateVersionsTableSql = """
        SELECT pg_advisory_xact_lock(5482119318840672611);
        CREATE TABLE IF NOT EXISTS public.tenant_schema_versions (
            schema_name text NOT NULL,
            db_context text NOT NULL,
            tenant_id uuid NOT NULL,
            tenant_key text NOT NULL,
            last_migration text NOT NULL,
            migrated_at timestamptz NOT NULL,
            CONSTRAINT pk_tenant_schema_versions PRIMARY KEY (schema_name, db_context)
        );
        """;

    // Command timeouts in seconds; 0 waits without limit (the cancellation token still cancels).
    private const int NoTimeout = 0;
    private const int UnlockTimeoutSeconds = 10;

    private const string ReadVersionSql = """
        SELECT last_migration FROM public.tenant_schema_versions
        WHERE schema_name = @schema AND db_context = @context
        """;

    private const string WriteVersionSql = """
        INSERT INTO public.tenant_schema_versions
            (schema_name, db_context, tenant_id, tenant_key, last_migration, migrated_at)
        VALUES (@schema, @context, @tenant_id, @tenant_key, @migration, @migrated_at)
        ON CONFLICT (schema_name, db_context) DO UPDATE SET
            tenant_id = EXCLUDED.tenant_id,
            tenant_key = EXCLUDED.tenant_key,
            last_migration = EXCLUDED.last_migration,
            migrated_at = EXCLUDED.migrated_at
        """;

    public async Task<bool> MigrateAsync<TContext>(TenantInfo tenant, CancellationToken cancellationToken = default)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(tenant);

        var contextName = typeof(TContext).Name;
        await using var scope = scopeFactory.CreateTenantScope(tenant);
        var context = scope.ServiceProvider.GetRequiredService<TContext>();
        var latest = context.Database.GetMigrations().LastOrDefault()
            ?? throw new InvalidOperationException($"The tenant DbContext {contextName} has no migrations.");

        // This scope only: a long migration is not a failure.
        context.Database.SetCommandTimeout(NoTimeout);

        // Opened through EF so the interceptor sets the search path; MigrateAsync reuses this connection.
        await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var connection = context.Database.GetDbConnection();
            var target = new Target(tenant, contextName, latest);
            if (IsUpToDate(await ReadVersionAsync(connection, target, cancellationToken).ConfigureAwait(false), latest))
            {
                return false;
            }

            await LockSchemaAsync(connection, tenant.Schema, cancellationToken).ConfigureAwait(false);
            try
            {
                return await MigrateLockedAsync(context, connection, target, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // Explicit: Npgsql resets the session only when the pooled connection is reused, not when it returns.
                await UnlockSchemaAsync(connection, tenant.Schema).ConfigureAwait(false);
            }
        }
        finally
        {
            await context.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Migration ids start with a timestamp and EF Core applies them in ordinal order. A recorded id after the latest
    /// one means a newer version of the service already migrated the schema (rolling deploy): never go back.
    /// </summary>
    private static bool IsUpToDate(string? recorded, string latest) =>
        recorded is not null && string.CompareOrdinal(recorded, latest) >= 0;

    private async Task<bool> MigrateLockedAsync(
        DbContext context,
        DbConnection connection,
        Target target,
        CancellationToken cancellationToken)
    {
        await ExecuteInTransactionAsync(connection, CreateVersionsTableSql, cancellationToken).ConfigureAwait(false);

        // Another instance may have finished while this one waited for the lock.
        if (IsUpToDate(await ReadVersionAsync(connection, target, cancellationToken).ConfigureAwait(false), target.Latest))
        {
            return false;
        }

        await using (var create = connection.CreateCommand())
        {
            create.CommandText = "CREATE SCHEMA IF NOT EXISTS " + TenantSearchPathInterceptor.QuoteIdentifier(target.Tenant.Schema);
            create.CommandTimeout = NoTimeout;
            await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Throws on a failing migration: the version row is written only after every migration succeeded.
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

        await using (var write = connection.CreateCommand())
        {
            write.CommandText = WriteVersionSql;
            write.CommandTimeout = NoTimeout;
            AddTargetParameters(write, target);
            AddParameter(write, "tenant_id", target.Tenant.Id);
            AddParameter(write, "tenant_key", target.Tenant.Key);
            AddParameter(write, "migration", target.Latest);
            AddParameter(write, "migrated_at", timeProvider.GetUtcNow());
            await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        LogMigrated(logger, target.Tenant.Id, target.Tenant.Schema, target.ContextName, target.Latest);
        return true;
    }

    /// <summary>Recorded last migration; null when the schema has no row or the table does not exist yet.</summary>
    private static async Task<string?> ReadVersionAsync(
        DbConnection connection,
        Target target,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = ReadVersionSql;
        AddTargetParameters(command, target);
        try
        {
            return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            // First tenant of the database: no DDL here, the locked path creates the table.
            return null;
        }
    }

    private static async Task LockSchemaAsync(DbConnection connection, string schema, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT pg_advisory_lock(@namespace, hashtext(@schema))";
        AddParameter(command, "namespace", SchemaLockNamespace);
        AddParameter(command, "schema", schema);
        // Another instance can hold the lock for as long as its migrations take.
        command.CommandTimeout = NoTimeout;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Never throws for a broken connection: it would hide the migration exception raised in the same <c>try</c>, and
    /// PostgreSQL releases the session locks when the session ends anyway.
    /// </summary>
    private async Task UnlockSchemaAsync(DbConnection connection, string schema)
    {
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT pg_advisory_unlock(@namespace, hashtext(@schema))";
            AddParameter(command, "namespace", SchemaLockNamespace);
            AddParameter(command, "schema", schema);
            command.CommandTimeout = UnlockTimeoutSeconds;
            await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DbException or InvalidOperationException or IOException)
        {
            // Type only: the message may carry connection or data details.
            LogUnlockFailed(logger, schema, exception.GetType().Name);
        }
    }

    private static async Task ExecuteInTransactionAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = sql;
            command.CommandTimeout = NoTimeout;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void AddTargetParameters(DbCommand command, Target target)
    {
        AddParameter(command, "schema", target.Tenant.Schema);
        AddParameter(command, "context", target.ContextName);
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Migrated schema {Schema} of tenant {TenantId} for {DbContext} to {Migration}")]
    private static partial void LogMigrated(ILogger logger, Guid tenantId, string schema, string dbContext, string migration);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Could not release the advisory lock of schema {Schema}: {ExceptionType}")]
    private static partial void LogUnlockFailed(ILogger logger, string schema, string exceptionType);

    private sealed record Target(TenantInfo Tenant, string ContextName, string Latest);
}
