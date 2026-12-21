using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Web.ErrorLog;

/// <summary>
/// Moves entries from <see cref="ErrorLogQueue"/> to <see cref="IErrorLogStore"/> in batches: when a batch is
/// full or when the flush interval passes. Storage failures are logged and the batch is dropped; they are
/// never recorded in the error log itself, so a broken storage cannot feed itself.
/// </summary>
internal sealed partial class ErrorLogWriter(
    ErrorLogQueue queue,
    IErrorLogStore store,
    IOptions<ErrorLogOptions> options,
    TimeProvider time,
    ILogger<ErrorLogWriter> logger) : BackgroundService
{
    private readonly int _batchSize = options.Value.BatchSize;
    private readonly List<ErrorLogEntry> _batch = new(options.Value.BatchSize);

    // Cancels storage only when the host shutdown timeout expires, not when stopping starts.
    private readonly CancellationTokenSource _abort = new();

    // Created here, not in ExecuteAsync: the host runs ExecuteAsync on the thread pool, and the interval must
    // count from when the writer exists.
    private readonly PeriodicTimer _timer = new(options.Value.FlushInterval, time);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(static state => ((CancellationTokenSource)state!).Cancel(), _abort);

        await base.StopAsync(cancellationToken).ConfigureAwait(false);

        // Base returns early only when the shutdown timeout expired; the loop may still own the batch then.
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        // Bounded to what is queued now, so producers cannot delay the shutdown.
        await DrainAsync(queue.Reader.Count, cancellationToken).ConfigureAwait(false);
    }

    public override void Dispose()
    {
        // Cancels the loop before its timer and token source go away.
        base.Dispose();
        _timer.Dispose();
        _abort.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tick = _timer.WaitForNextTickAsync(stoppingToken).AsTask();
        Task<bool>? ready = null;

        try
        {
            // One step per iteration (a tick or a batch), so a due tick runs between batches even when the
            // queue never empties, which is when drops happen.
            while (!stoppingToken.IsCancellationRequested)
            {
                if (tick.IsCompleted)
                {
                    // False once the timer is disposed: the host was disposed without stopping.
                    if (!await tick.ConfigureAwait(false))
                    {
                        return;
                    }

                    tick = _timer.WaitForNextTickAsync(stoppingToken).AsTask();
                    ReportDropped();

                    // Bounded to what is queued now, so producers cannot keep the tick running.
                    await DrainAsync(queue.Reader.Count, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                while (_batch.Count < _batchSize && queue.Reader.TryRead(out var entry))
                {
                    _batch.Add(entry);
                }

                // Only full batches here; a partial batch waits for the next tick.
                if (_batch.Count == _batchSize)
                {
                    await FlushAsync().ConfigureAwait(false);
                    continue;
                }

                ready ??= queue.Reader.WaitToReadAsync(stoppingToken).AsTask();
                await Task.WhenAny(ready, tick).ConfigureAwait(false);
                if (ready.IsCompleted)
                {
                    var more = await ready.ConfigureAwait(false);
                    ready = null;
                    if (!more)
                    {
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: StopAsync stores what is left.
        }
    }

    /// <summary>Stores the current batch and at most <paramref name="limit"/> queued entries, in batches.</summary>
    private async Task DrainAsync(int limit, CancellationToken cancellationToken)
    {
        var remaining = limit;
        while (!cancellationToken.IsCancellationRequested)
        {
            while (_batch.Count < _batchSize && remaining > 0 && queue.Reader.TryRead(out var entry))
            {
                _batch.Add(entry);
                remaining--;
            }

            if (_batch.Count == 0)
            {
                return;
            }

            await FlushAsync().ConfigureAwait(false);
        }
    }

    private async Task FlushAsync()
    {
        var entries = _batch.ToArray();
        _batch.Clear();

        try
        {
            await store.StoreAsync(entries, _abort.Token).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Any storage failure drops the batch; the writer keeps running.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogStoreFailed(logger, exception, entries.Length);
        }
    }

    private void ReportDropped()
    {
        var dropped = queue.TakeDropped();
        if (dropped > 0)
        {
            LogDropped(logger, dropped);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error log queue full, {DroppedCount} entries dropped")]
    private static partial void LogDropped(ILogger logger, long droppedCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error log storage failed, {EntryCount} entries dropped")]
    private static partial void LogStoreFailed(ILogger logger, Exception exception, int entryCount);
}
