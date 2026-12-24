using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.SharedKernel.Results;
using Platform.Web.ErrorLog;

namespace Platform.MultiTenancy;

/// <summary>
/// One pass at startup: migrates, one tenant at a time, every tenant listed in <c>public.tenant_schema_versions</c>
/// for the DbContext and then the other tenants of the optional <see cref="ITenantDirectory"/>, through the shared
/// provisioner (same locks and ready set as lazy provisioning). A failing tenant or directory is logged and recorded;
/// the rest still run. Option <c>Platform:MultiTenancy:MigrateOnStartup</c>
/// (default true). Each tenant gets its own DI scope: <c>TenantSchemaMigrator</c> creates it with the tenant set, so
/// the runner itself never opens a tenant scope.
/// </summary>
internal sealed partial class TenantMigrationRunner<TContext>(
    IServiceScopeFactory scopeFactory,
    TenantSchemaProvisioner<TContext> provisioner,
    IErrorLog errorLog,
    IConfiguration configuration,
    ILogger<TenantMigrationRunner<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    internal const string OptionKey = "Platform:MultiTenancy:MigrateOnStartup";

    private const string ListSql = """
        SELECT tenant_id, tenant_key FROM public.tenant_schema_versions
        WHERE db_context = @context ORDER BY schema_name
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!(bool.TryParse(configuration[OptionKey], out var enabled) ? enabled : true))
        {
            return;
        }

        // Do not hold the host start while listing tenants.
        await Task.Yield();
        try
        {
            var keysById = new Dictionary<Guid, string>();
            var idsByKey = new Dictionary<string, Guid>(StringComparer.Ordinal);
            var recorded = await ListTenantsAsync(stoppingToken).ConfigureAwait(false);
            foreach (var tenant in recorded)
            {
                stoppingToken.ThrowIfCancellationRequested();
                keysById.TryAdd(tenant.Id, tenant.Key);
                idsByKey.TryAdd(tenant.Key, tenant.Id);
                await MigrateOneAsync(tenant, stoppingToken).ConfigureAwait(false);
            }

            // Asked only now: a slow directory never delays the upgrade of tenants with data.
            var count = recorded.Count;
            foreach (var tenant in await ListDirectoryAsync(stoppingToken).ConfigureAwait(false))
            {
                stoppingToken.ThrowIfCancellationRequested();
                if (keysById.TryGetValue(tenant.Id, out var knownKey))
                {
                    if (!string.Equals(knownKey, tenant.Key, StringComparison.Ordinal))
                    {
                        LogConflict(logger, tenant.Id, tenant.Id);
                    }

                    continue;
                }

                if (idsByKey.TryGetValue(tenant.Key, out var knownId))
                {
                    LogConflict(logger, tenant.Id, knownId);
                    continue;
                }

                keysById.Add(tenant.Id, tenant.Key);
                idsByKey.Add(tenant.Key, tenant.Id);
                count++;
                await MigrateOneAsync(tenant, stoppingToken).ConfigureAwait(false);
            }

            LogDone(logger, count);
        }
        catch (OperationCanceledException) when (IsShutdown(stoppingToken))
        {
            // Shutdown during or between tenants.
        }
        catch (Exception exception)
        {
            LogListFailed(logger, exception);
            errorLog.Record(new UnexpectedError(GeneralErrorCodes.Unexpected, exception));
        }
    }

    private async Task MigrateOneAsync(TenantInfo tenant, CancellationToken cancellationToken)
    {
        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["TenantId"] = tenant.Id });
        try
        {
            await provisioner.EnsureAsync(tenant, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (IsShutdown(cancellationToken))
        {
            throw;
        }
        catch (Exception exception)
        {
            LogFailed(logger, exception, tenant.Id, tenant.Schema);
            errorLog.Record(new UnexpectedError(GeneralErrorCodes.Unexpected, exception) { TenantId = tenant.Id });
        }
    }

    // The shared run is cancelled by the host before the stopping token of this service is.
    private bool IsShutdown(CancellationToken stoppingToken) =>
        stoppingToken.IsCancellationRequested || provisioner.Stopping.IsCancellationRequested;

    /// <summary>Empty without a directory, or when it fails.</summary>
    private async Task<IReadOnlyList<TenantInfo>> ListDirectoryAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var directory = scope.ServiceProvider.GetService<ITenantDirectory>();

            // WaitAsync: shutdown does not depend on the implementation honoring the token.
            return directory is null
                ? []
                : await directory.ListAsync(cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Includes a cancellation that is not the shutdown, such as an HTTP timeout.
            LogDirectoryFailed(logger, exception);
            errorLog.Record(new UnexpectedError(GeneralErrorCodes.Unexpected, exception));
            return [];
        }
    }

    private async Task<List<TenantInfo>> ListTenantsAsync(CancellationToken cancellationToken)
    {
        string? connectionString;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            // Resolving the context opens nothing; only its connection string is needed.
            connectionString = scope.ServiceProvider.GetRequiredService<TContext>().Database.GetConnectionString();
        }

        var tenants = new List<TenantInfo>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(ListSql, connection);
        command.Parameters.AddWithValue("context", typeof(TContext).Name);
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                tenants.Add(new TenantInfo(reader.GetGuid(0), reader.GetString(1)));
            }
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            // No tenant was ever provisioned: nothing to upgrade.
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Startup migration of schema {Schema} of tenant {TenantId} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid tenantId, string schema);

    [LoggerMessage(Level = LogLevel.Error, Message = "Startup tenant migration run failed")]
    private static partial void LogListFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Startup tenant migration run could not list the tenant directory")]
    private static partial void LogDirectoryFailed(ILogger logger, Exception exception);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Skipped tenant {TenantId} of the directory: its id or key conflicts with tenant {OtherTenantId}")]
    private static partial void LogConflict(ILogger logger, Guid tenantId, Guid otherTenantId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Startup tenant migration pass finished: {Count} tenants")]
    private static partial void LogDone(ILogger logger, int count);
}
