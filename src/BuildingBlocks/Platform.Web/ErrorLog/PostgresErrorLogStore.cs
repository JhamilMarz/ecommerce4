using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Web.Logging;

namespace Platform.Web.ErrorLog;

/// <summary>
/// Stores error log entries in <c>diagnostics.error_log</c> of the <c>ops</c> database (connection string
/// <c>Ops</c>). Without a connection string the entries are discarded. The table is created on first use and
/// again after every failure, so the store recovers when the database comes back.
/// </summary>
internal sealed class PostgresErrorLogStore : IErrorLogStore, IAsyncDisposable
{
    public const string ConnectionStringName = "Ops";

    // One statement and one round trip per batch: every column travels as one array parameter.
    private const string InsertSql = """
        INSERT INTO diagnostics.error_log (
            id, occurred_at, service, trace_id, tenant_id, user_id, code,
            method, path, exception_type, message, stack_trace)
        SELECT * FROM unnest(
            @id, @occurred_at, @service, @trace_id, @tenant_id, @user_id, @code,
            @method, @path, @exception_type, @message, @stack_trace)
        """;

    private readonly NpgsqlDataSource? _dataSource;
    private volatile bool _schemaReady;

    public PostgresErrorLogStore(IConfiguration configuration, PlatformService service)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            // Error details can contain row values, which can be personal data.
            IncludeErrorDetail = false,
        };
        if (string.IsNullOrEmpty(builder.ApplicationName))
        {
            builder.ApplicationName = service.Name;
        }

        _dataSource = NpgsqlDataSource.Create(builder);
    }

    /// <summary>False when the <c>Ops</c> connection string is missing.</summary>
    public bool IsConfigured => _dataSource is not null;

    /// <summary>The connection string in use, without the password.</summary>
    internal string? ConnectionString => _dataSource?.ConnectionString;

    /// <summary>Creates the table when missing. Throws when the database cannot be reached.</summary>
    public async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        if (_dataSource is null || _schemaReady)
        {
            return;
        }

        await ErrorLogSchema.EnsureCreatedAsync(_dataSource, cancellationToken).ConfigureAwait(false);
        _schemaReady = true;
    }

    public async Task StoreAsync(IReadOnlyList<ErrorLogEntry> entries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (_dataSource is null || entries.Count == 0)
        {
            return;
        }

        try
        {
            await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
            await InsertAsync(_dataSource, entries, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The database may have been recreated meanwhile: check the table again next time.
            _schemaReady = false;
            throw;
        }
    }

    public ValueTask DisposeAsync() => _dataSource?.DisposeAsync() ?? ValueTask.CompletedTask;

    private static async Task InsertAsync(
        NpgsqlDataSource dataSource,
        IReadOnlyList<ErrorLogEntry> entries,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(InsertSql);
        var parameters = command.Parameters;
        Add(parameters, "id", NpgsqlDbType.Uuid, entries, static e => e.Id);
        Add(parameters, "occurred_at", NpgsqlDbType.TimestampTz, entries, static e => e.OccurredAt.ToUniversalTime());
        Add(parameters, "service", NpgsqlDbType.Text, entries, static e => e.Service);
        Add(parameters, "trace_id", NpgsqlDbType.Text, entries, static e => e.TraceId);
        Add(parameters, "tenant_id", NpgsqlDbType.Uuid, entries, static e => e.TenantId);
        Add(parameters, "user_id", NpgsqlDbType.Uuid, entries, static e => e.UserId);
        Add(parameters, "code", NpgsqlDbType.Text, entries, static e => e.Code);
        Add(parameters, "method", NpgsqlDbType.Text, entries, static e => e.Method);
        Add(parameters, "path", NpgsqlDbType.Text, entries, static e => e.Path);
        Add(parameters, "exception_type", NpgsqlDbType.Text, entries, static e => e.ExceptionType);
        Add(parameters, "message", NpgsqlDbType.Text, entries, static e => e.Message);
        Add(parameters, "stack_trace", NpgsqlDbType.Text, entries, static e => e.StackTrace);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void Add<T>(
        NpgsqlParameterCollection parameters,
        string name,
        NpgsqlDbType type,
        IReadOnlyList<ErrorLogEntry> entries,
        Func<ErrorLogEntry, T> value)
    {
        var values = new T[entries.Count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = value(entries[i]);
        }

        parameters.Add(new NpgsqlParameter<T[]>(name, NpgsqlDbType.Array | type) { TypedValue = values });
    }
}
