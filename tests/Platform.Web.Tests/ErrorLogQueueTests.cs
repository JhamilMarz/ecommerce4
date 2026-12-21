using System.Diagnostics;
using Platform.Web.ErrorLog;

namespace Platform.Web.Tests;

public sealed class ErrorLogQueueTests
{
    [Fact]
    public void Record_ErrorDuringRequest_QueuesEntryWithEveryColumn()
    {
        using var log = new ErrorLogHarness();
        var tenant = Guid.NewGuid();
        var user = Guid.NewGuid();
        var exception = Thrown(new InvalidOperationException("outer", new ArgumentException("inner")));

        log.Queue.Record(new UnexpectedError("ORDERS.SYNC_FAILED", exception)
        {
            TraceId = "0af7651916cd43dd8448eb211c80319c",
            TenantId = tenant,
            UserId = user,
            Method = "POST",
            Path = "/api/orders/42?email=jane@example.com#top",
        });

        Assert.True(log.Queue.Reader.TryRead(out var entry));
        Assert.Equal(7, entry.Id.Version);
        Assert.Equal(log.Time.GetUtcNow(), entry.OccurredAt);
        Assert.Equal("orders", entry.Service);
        Assert.Equal("0af7651916cd43dd8448eb211c80319c", entry.TraceId);
        Assert.Equal(tenant, entry.TenantId);
        Assert.Equal(user, entry.UserId);
        Assert.Equal("ORDERS.SYNC_FAILED", entry.Code);
        Assert.Equal("POST", entry.Method);
        Assert.Equal("/api/orders/42", entry.Path);
        Assert.Equal(typeof(InvalidOperationException).FullName, entry.ExceptionType);
        Assert.Equal("outer", entry.Message);
        Assert.Contains(nameof(Thrown), entry.StackTrace, StringComparison.Ordinal);
        Assert.Contains("inner", entry.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public void Record_BackgroundJobWithoutRequest_LeavesOptionalColumnsEmpty()
    {
        using var log = new ErrorLogHarness();

        log.Queue.Record(ErrorLogHarness.Error());

        Assert.True(log.Queue.Reader.TryRead(out var entry));
        Assert.Null(entry.TenantId);
        Assert.Null(entry.UserId);
        Assert.Null(entry.Method);
        Assert.Null(entry.Path);
        Assert.Matches("^[0-9a-f]{32}$", entry.TraceId);
        Assert.NotEqual(new string('0', 32), entry.TraceId);
    }

    [Fact]
    public void Record_WithCurrentActivity_UsesItsTraceId()
    {
        using var log = new ErrorLogHarness();
        using var activity = new Activity("job");
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();

        log.Queue.Record(ErrorLogHarness.Error());

        Assert.True(log.Queue.Reader.TryRead(out var entry));
        Assert.Equal(activity.TraceId.ToHexString(), entry.TraceId);
    }

    [Fact]
    public void Record_TimePasses_IdsAreVersion7AndOrdered()
    {
        using var log = new ErrorLogHarness();

        log.Queue.Record(ErrorLogHarness.Error());
        log.Time.Advance(TimeSpan.FromMilliseconds(5));
        log.Queue.Record(ErrorLogHarness.Error());

        Assert.True(log.Queue.Reader.TryRead(out var first));
        Assert.True(log.Queue.Reader.TryRead(out var second));
        Assert.Equal(TimeSpan.FromMilliseconds(5), second.OccurredAt - first.OccurredAt);
        Assert.True(string.CompareOrdinal(first.Id.ToString(), second.Id.ToString()) < 0);
    }

    [Fact]
    public void Record_LongTexts_AreCutAtMaximumLength()
    {
        using var log = new ErrorLogHarness();
        var message = new string('m', ErrorLogEntry.StackTraceMaxLength + 10);

        log.Queue.Record(new UnexpectedError("GENERAL.UNEXPECTED", new InvalidOperationException(message))
        {
            Path = "/" + new string('p', ErrorLogEntry.PathMaxLength + 10),
        });

        Assert.True(log.Queue.Reader.TryRead(out var entry));
        Assert.Equal(ErrorLogEntry.MessageMaxLength, entry.Message.Length);
        Assert.Equal(ErrorLogEntry.StackTraceMaxLength, entry.StackTrace.Length);
        Assert.Equal(ErrorLogEntry.PathMaxLength, entry.Path!.Length);
    }

    [Fact]
    public void Record_CutInsideSurrogatePair_KeepsTextValid()
    {
        using var log = new ErrorLogHarness();
        var message = new string('m', ErrorLogEntry.MessageMaxLength - 1) + "😀";

        log.Queue.Record(new UnexpectedError("GENERAL.UNEXPECTED", new InvalidOperationException(message)));

        Assert.True(log.Queue.Reader.TryRead(out var entry));
        Assert.Equal(ErrorLogEntry.MessageMaxLength - 1, entry.Message.Length);
    }

    [Fact]
    public void Record_EmptyCode_UsesUnexpected()
    {
        using var log = new ErrorLogHarness();

        log.Queue.Record(new UnexpectedError(" ", new InvalidOperationException("x")));

        Assert.True(log.Queue.Reader.TryRead(out var entry));
        Assert.Equal("GENERAL.UNEXPECTED", entry.Code);
    }

    [Fact]
    public void Record_FullQueue_DropsNewEntryAndCountsIt()
    {
        using var log = new ErrorLogHarness(capacity: 2, batchSize: 2);

        log.Queue.Record(ErrorLogHarness.Error("first"));
        log.Queue.Record(ErrorLogHarness.Error("second"));
        log.Queue.Record(ErrorLogHarness.Error("third"));

        Assert.Equal(1, log.Queue.TakeDropped());
        Assert.Equal(0, log.Queue.TakeDropped());
        Assert.True(log.Queue.Reader.TryRead(out var first));
        Assert.True(log.Queue.Reader.TryRead(out var second));
        Assert.False(log.Queue.Reader.TryRead(out _));
        Assert.Equal(["first", "second"], [first.Message, second.Message]);
    }

    [Fact]
    public void Record_InvalidInput_NeverThrowsAndCountsDrop()
    {
        using var log = new ErrorLogHarness();

        log.Queue.Record(null!);
        log.Queue.Record(new UnexpectedError("GENERAL.UNEXPECTED", null!));
        log.Queue.Record(new UnexpectedError("GENERAL.UNEXPECTED", new BrokenException()));

        Assert.Equal(3, log.Queue.TakeDropped());
        Assert.False(log.Queue.Reader.TryRead(out _));
    }

    private static InvalidOperationException Thrown(InvalidOperationException exception)
    {
        try
        {
            throw exception;
        }
        catch (InvalidOperationException caught)
        {
            return caught;
        }
    }

    private sealed class BrokenException : Exception
    {
        public override string ToString() => throw new InvalidOperationException("cannot format");
    }
}
