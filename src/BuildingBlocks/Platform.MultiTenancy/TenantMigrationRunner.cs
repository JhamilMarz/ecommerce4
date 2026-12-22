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
/// for the DbContext, through the shared provisioner (same locks and ready set as lazy provisioning). A failing
/// tenant is logged and recorded; the rest still run. Option <c>Platform:MultiTenancy:MigrateOnStartup</c>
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
            var tenants = await ListTenantsAsync(stoppingToken).ConfigureAwait(false);
            foreach (var tenant in tenants)
            {
                stoppingToken.ThrowIfCancellationRequested();
                await MigrateOneAsync(tenant, stoppingToken).ConfigureAwait(false);
            }

            LogDone(logger, tenants.Count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown between tenants.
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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogFailed(logger, exception, tenant.Id, tenant.Schema);
            errorLog.Record(new UnexpectedError(GeneralErrorCodes.Unexpected, exception) { TenantId = tenant.Id });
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Startup tenant migration pass finished: {Count} tenants")]
    private static partial void LogDone(ILogger logger, int count);
}
