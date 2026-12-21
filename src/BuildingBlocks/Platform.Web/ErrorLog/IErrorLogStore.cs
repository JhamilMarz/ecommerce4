namespace Platform.Web.ErrorLog;

/// <summary>Persists batches of error log entries. Called by one writer, never concurrently.</summary>
internal interface IErrorLogStore
{
    Task StoreAsync(IReadOnlyList<ErrorLogEntry> entries, CancellationToken cancellationToken);
}
