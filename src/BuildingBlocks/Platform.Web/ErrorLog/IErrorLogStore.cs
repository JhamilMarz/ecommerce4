namespace Platform.Web.ErrorLog;

/// <summary>Persists batches of error log entries. Called by one writer, never concurrently.</summary>
internal interface IErrorLogStore
{
    Task StoreAsync(IReadOnlyList<ErrorLogEntry> entries, CancellationToken cancellationToken);
}

/// <summary>Default until a real storage is registered: discards the entries.</summary>
internal sealed class NullErrorLogStore : IErrorLogStore
{
    public Task StoreAsync(IReadOnlyList<ErrorLogEntry> entries, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
