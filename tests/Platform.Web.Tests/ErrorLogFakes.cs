using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Platform.Web.ErrorLog;
using Platform.Web.Logging;

namespace Platform.Web.Tests;

/// <summary>Records every store attempt, then runs the optional behavior (fail, hang, …).</summary>
internal sealed class FakeErrorLogStore : IErrorLogStore
{
    private readonly Channel<IReadOnlyList<ErrorLogEntry>> _attempts = Channel.CreateUnbounded<IReadOnlyList<ErrorLogEntry>>();

    public Func<IReadOnlyList<ErrorLogEntry>, CancellationToken, Task>? Behavior { get; set; }

    public async Task StoreAsync(IReadOnlyList<ErrorLogEntry> entries, CancellationToken cancellationToken)
    {
        _attempts.Writer.TryWrite(entries);
        if (Behavior is not null)
        {
            await Behavior(entries, cancellationToken);
        }
    }

    /// <summary>Waits for the next store attempt. The timeout only ends a broken test; passing tests never reach it.</summary>
    public Task<IReadOnlyList<ErrorLogEntry>> NextAttemptAsync() =>
        _attempts.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(30));

    public bool HasPendingAttempt => _attempts.Reader.Count > 0;
}

internal sealed class ListLogger<T> : ILogger<T>
{
    public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue((logLevel, formatter(state, exception), exception));
}

/// <summary>A queue and its writer on a fake clock, as the host would build them.</summary>
internal sealed class ErrorLogHarness : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    public ErrorLogHarness(int capacity = 100, int batchSize = 10)
    {
        var options = Options.Create(new ErrorLogOptions
        {
            Capacity = capacity,
            BatchSize = batchSize,
            FlushInterval = Interval,
        });
        Queue = new ErrorLogQueue(options, Time, new PlatformService("orders"));
        Writer = new ErrorLogWriter(Queue, Store, options, Time, Logger);
    }

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));

    public FakeErrorLogStore Store { get; } = new();

    public ListLogger<ErrorLogWriter> Logger { get; } = new();

    public ErrorLogQueue Queue { get; }

    public ErrorLogWriter Writer { get; }

    public IEnumerable<string> Warnings =>
        Logger.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message);

    public static UnexpectedError Error(string message = "boom") =>
        new("GENERAL.UNEXPECTED", new InvalidOperationException(message));

    public void Record(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Queue.Record(Error($"failure {i}"));
        }
    }

    public Task StartAsync() => Writer.StartAsync(TestContext.Current.CancellationToken);

    public void Dispose() => Writer.Dispose();
}
