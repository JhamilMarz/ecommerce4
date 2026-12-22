using System.Data;
using System.Data.Common;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.SharedKernel.Results;
using Platform.Web.ErrorLog;

namespace Platform.Persistence;

/// <summary>
/// Creates the schema of one module and applies its pending migrations in the background (ADR-0013), under one
/// session advisory lock shared by every module and instance. No connection or connection lost → <c>Warning</c>; any other
/// failure → <c>Error</c> + error log. Both retry after a delay that doubles up to <see cref="MaxDelay"/>.
/// Logs carry the exception type only: messages can quote connection data.
/// </summary>
internal sealed partial class ModuleSchemaMigrator<TContext>(
    IServiceScopeFactory scopeFactory,
    IEnumerable<ModuleSchemaTarget> targets,
    IErrorLog errorLog,
    TimeProvider timeProvider,
    ILogger<ModuleSchemaMigrator<TContext>> logger) : BackgroundService, IModuleSchemaStatus
    where TContext : DbContext
{
    /// <summary>One key for all modules: their migrations run one at a time (registry in docs/conventions.md).</summary>
    internal const long LockKey = 2817640915523378164;

    internal static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(1);

    // Command timeouts in seconds; 0 waits without limit.
    private const int NoTimeout = 0;
    private const int UnlockTimeoutSeconds = 10;

    private readonly ModuleSchemaTarget _target = targets.Single(target => target.ContextType == typeof(TContext));
    private volatile bool _isMigrated;

    public string Schema => _target.Schema;

    public bool IsMigrated => _isMigrated;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_target.IsConfigured)
        {
            LogNotConfigured(logger, Schema, PersistenceExtensions.ConnectionStringName);
            return;
        }

        // Do not hold the host start while the database answers.
        await Task.Yield();
        var delay = FirstDelay;
        while (true)
        {
            try
            {
                if (await TryMigrateAsync(delay, stoppingToken).ConfigureAwait(false))
                {
                    _isMigrated = true;
                    return;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogFailed(logger, Schema, exception.GetType().Name, delay);
                errorLog.Record(new UnexpectedError(GeneralErrorCodes.Unexpected, exception));
            }

            try
            {
                await Task.Delay(delay, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = delay * 2 > MaxDelay ? MaxDelay : delay * 2;
        }
    }

    /// <summary>
    /// For failures to connect only. On an open connection the same exceptions (command timeout, deadlock, lock not
    /// available) are failures of the migration.
    /// </summary>
    private static bool IsConnectFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is NpgsqlException { IsTransient: true } or SocketException or TimeoutException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>False when the database is unavailable; throws when the migration itself fails.</summary>
    private async Task<bool> TryMigrateAsync(TimeSpan nextDelay, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TContext>().Database;

        // This scope only: a long migration is not a failure, and the host stop still cancels it.
        database.SetCommandTimeout(NoTimeout);
        try
        {
            // MigrateAsync reuses this connection, so the session lock covers it.
            await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsConnectFailure(exception))
        {
            LogUnavailable(logger, Schema, exception.GetType().Name, nextDelay);
            return false;
        }

        var connection = database.GetDbConnection();
        try
        {
            await MigrateAsync(database, connection, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (
            connection.State != ConnectionState.Open && !cancellationToken.IsCancellationRequested)
        {
            // The connection was lost on the way.
            LogUnavailable(logger, Schema, exception.GetType().Name, nextDelay);
            return false;
        }
        finally
        {
            await database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    private async Task MigrateAsync(DatabaseFacade database, DbConnection connection, CancellationToken cancellationToken)
    {
        // Another instance can hold the lock for as long as its migrations take.
        await ExecuteAsync(connection, $"SELECT pg_advisory_lock({LockKey})", NoTimeout, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            // The schema name is validated snake_case at registration.
            await ExecuteAsync(connection, $"CREATE SCHEMA IF NOT EXISTS \"{Schema}\"", NoTimeout, cancellationToken)
                .ConfigureAwait(false);
            var pending = await CountPendingAsync(database, cancellationToken).ConfigureAwait(false);
            if (pending > 0)
            {
                await database.MigrateAsync(cancellationToken).ConfigureAwait(false);
                LogMigrated(logger, Schema, pending);
            }
        }
        finally
        {
            // A lost session has no lock left to release.
            if (connection.State == ConnectionState.Open)
            {
                await UnlockAsync(connection).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Creates the history table first: EF Core logs an <c>Error</c> when it reads one that does not exist yet.
    /// </summary>
    private static async Task<int> CountPendingAsync(DatabaseFacade database, CancellationToken cancellationToken)
    {
        await database.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancellationToken).ConfigureAwait(false);
        return (await database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Count();
    }

    private static async Task ExecuteAsync(
        DbConnection connection,
        string sql,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = timeoutSeconds;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Never throws: it would hide the migration exception raised in the same <c>try</c>, and PostgreSQL releases
    /// session locks when the session ends anyway.
    /// </summary>
    private async Task UnlockAsync(DbConnection connection)
    {
        try
        {
            await ExecuteAsync(
                connection,
                $"SELECT pg_advisory_unlock({LockKey})",
                UnlockTimeoutSeconds,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DbException or InvalidOperationException or IOException)
        {
            LogUnlockFailed(logger, Schema, exception.GetType().Name);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Connection string {ConnectionStringName} is missing, module schema {Schema} is not migrated")]
    private static partial void LogNotConfigured(ILogger logger, string schema, string connectionStringName);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Database unavailable for module schema {Schema} ({ExceptionType}), next attempt in {Delay}")]
    private static partial void LogUnavailable(ILogger logger, string schema, string exceptionType, TimeSpan delay);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Migration of module schema {Schema} failed ({ExceptionType}), next attempt in {Delay}")]
    private static partial void LogFailed(ILogger logger, string schema, string exceptionType, TimeSpan delay);

    [LoggerMessage(Level = LogLevel.Information, Message = "Module schema {Schema} migrated: {Count} migrations applied")]
    private static partial void LogMigrated(ILogger logger, string schema, int count);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Releasing the migration lock of module schema {Schema} failed ({ExceptionType})")]
    private static partial void LogUnlockFailed(ILogger logger, string schema, string exceptionType);
}
