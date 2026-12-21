using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Platform.MultiTenancy;

/// <summary>
/// Scoped, one per DbContext. Before a connection opens it requires a tenant; once open it sets
/// <c>search_path</c> to the tenant schema only, so unqualified tables never resolve to another schema.
/// Npgsql resets the session (<c>DISCARD ALL</c>) when the connection returns to the pool.
/// </summary>
internal sealed class TenantSearchPathInterceptor(ITenantContext tenantContext) : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        _ = RequireTenant();
        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        _ = RequireTenant();
        return ValueTask.FromResult(result);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = CreateSetSearchPath(connection);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var command = CreateSetSearchPath(connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Double-quoted identifier; the schema comes from a validated key, quoting is defense in depth.</summary>
    internal static string QuoteIdentifier(string identifier) =>
        "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private TenantInfo RequireTenant() =>
        tenantContext.Tenant
        ?? throw new InvalidOperationException(
            "A tenant DbContext opened a connection without a tenant. Use a request with a tenant token, "
            + "or set the tenant explicitly (CreateTenantScope).");

    private DbCommand CreateSetSearchPath(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SET search_path TO " + QuoteIdentifier(RequireTenant().Schema);
        return command;
    }
}
