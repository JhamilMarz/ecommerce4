namespace Platform.Web.ErrorLog;

/// <summary>
/// Records unexpected errors (5xx, failed background jobs) for support. Entries are queued and stored in
/// batches in the background, so callers never wait for storage. Usable with or without an HTTP request.
/// </summary>
public interface IErrorLog
{
    /// <summary>
    /// Queues the error and returns at once. Never blocks and never throws: when the queue is full, or the
    /// entry cannot be built, it is dropped and counted in a periodic warning.
    /// </summary>
    void Record(UnexpectedError unexpectedError);
}
