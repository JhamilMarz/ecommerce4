namespace Platform.Web.Tests;

public sealed class ErrorLogWriterTests
{
    [Fact]
    public async Task Writer_BatchFull_StoresWithoutWaitingForInterval()
    {
        using var log = new ErrorLogHarness(batchSize: 3);
        await log.StartAsync();

        log.Record(3);

        var batch = await log.Store.NextAttemptAsync();
        Assert.Equal(["failure 0", "failure 1", "failure 2"], batch.Select(e => e.Message));
        await log.Writer.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Writer_IntervalPasses_StoresPartialBatchOnce()
    {
        using var log = new ErrorLogHarness(batchSize: 10);
        await log.StartAsync();

        log.Record(2);
        Assert.False(log.Store.HasPendingAttempt);
        log.Time.Advance(ErrorLogHarness.Interval);

        var batch = await log.Store.NextAttemptAsync();
        Assert.Equal(2, batch.Count);
        await log.Writer.StopAsync(TestContext.Current.CancellationToken);
        Assert.False(log.Store.HasPendingAttempt);
    }

    [Fact]
    public async Task Writer_MoreThanOneBatchQueued_StoresInBatchSize()
    {
        using var log = new ErrorLogHarness(batchSize: 2);
        log.Record(5);
        await log.StartAsync();

        log.Time.Advance(ErrorLogHarness.Interval);

        Assert.Equal(2, (await log.Store.NextAttemptAsync()).Count);
        Assert.Equal(2, (await log.Store.NextAttemptAsync()).Count);
        Assert.Single(await log.Store.NextAttemptAsync());
        await log.Writer.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Writer_QueueOverflows_WarnsOncePerIntervalWithDroppedCount()
    {
        using var log = new ErrorLogHarness(capacity: 2, batchSize: 2);
        log.Record(5);
        await log.StartAsync();
        Assert.Equal(2, (await log.Store.NextAttemptAsync()).Count);

        // Each tick reports drops before storing, so the stored entry proves the tick was handled.
        log.Record(1);
        log.Time.Advance(ErrorLogHarness.Interval);
        await log.Store.NextAttemptAsync();
        log.Record(1);
        log.Time.Advance(ErrorLogHarness.Interval);
        await log.Store.NextAttemptAsync();

        var warning = Assert.Single(log.Warnings);
        Assert.Contains("3 entries dropped", warning, StringComparison.Ordinal);
        await log.Writer.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Writer_QueueStaysFull_StillWarnsOncePerIntervalAndStops()
    {
        using var log = new ErrorLogHarness(capacity: 2, batchSize: 1);
        using var step = new SemaphoreSlim(0);

        // Every store refills the queue past its capacity, so the queue never empties and drops never stop.
        // Each store then waits for the test, so the writer cannot run ahead of it.
        log.Store.Behavior = async (_, _) =>
        {
            log.Record(3);
            await step.WaitAsync(TestContext.Current.CancellationToken);
        };
        log.Record(1);
        await log.StartAsync();
        await log.Store.NextAttemptAsync();

        for (var interval = 1; interval <= 3; interval++)
        {
            log.Time.Advance(ErrorLogHarness.Interval);

            // The writer keeps storing full batches; the due tick must still run between them.
            for (var batches = 0; log.Warnings.Count() < interval; batches++)
            {
                Assert.True(batches < 1_000, $"No drop warning after {batches} batches in interval {interval}.");
                step.Release();
                await log.Store.NextAttemptAsync();
            }
        }

        var warnings = log.Warnings.ToList();
        Assert.Equal(3, warnings.Count);
        Assert.All(warnings, w => Assert.Matches(@"queue full, [1-9]\d* entries dropped", w));

        // Producers keep writing while the host stops.
        log.Store.Behavior = (_, _) =>
        {
            log.Record(3);
            return Task.CompletedTask;
        };
        step.Release();
        await log.Writer.StopAsync(TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Writer_StorageFails_WarnsDropsBatchAndContinues()
    {
        using var log = new ErrorLogHarness(batchSize: 1);
        var failures = 0;
        log.Store.Behavior = (_, _) => Interlocked.Increment(ref failures) == 1
            ? throw new InvalidOperationException("database down")
            : Task.CompletedTask;
        await log.StartAsync();

        log.Queue.Record(ErrorLogHarness.Error("lost"));
        Assert.Equal("lost", Assert.Single(await log.Store.NextAttemptAsync()).Message);
        log.Queue.Record(ErrorLogHarness.Error("stored"));
        Assert.Equal("stored", Assert.Single(await log.Store.NextAttemptAsync()).Message);

        var warning = Assert.Single(log.Logger.Entries);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, warning.Level);
        Assert.Contains("1 entries dropped", warning.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(warning.Exception);

        // The failure is not queued for the error log itself.
        await log.Writer.StopAsync(TestContext.Current.CancellationToken);
        Assert.False(log.Store.HasPendingAttempt);
        Assert.False(log.Queue.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Writer_Shutdown_StoresPendingEntries()
    {
        using var log = new ErrorLogHarness(batchSize: 10);
        await log.StartAsync();
        log.Record(3);

        await log.Writer.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, (await log.Store.NextAttemptAsync()).Count);
        Assert.False(log.Store.HasPendingAttempt);
    }

    [Fact]
    public async Task Writer_ShutdownTimeoutExpires_StopsWaitingForStorage()
    {
        using var log = new ErrorLogHarness(batchSize: 10);
        log.Store.Behavior = (_, token) => Task.Delay(Timeout.Infinite, token);
        await log.StartAsync();
        log.Record(3);
        using var shutdown = new CancellationTokenSource();

        var stopping = log.Writer.StopAsync(shutdown.Token);
        await log.Store.NextAttemptAsync();
        Assert.False(stopping.IsCompleted);
        await shutdown.CancelAsync();

        await stopping.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Contains(log.Warnings, w => w.Contains("3 entries dropped", StringComparison.Ordinal));
    }
}
