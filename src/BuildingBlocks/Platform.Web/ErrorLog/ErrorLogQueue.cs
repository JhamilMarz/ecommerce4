using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using Platform.SharedKernel.Results;
using Platform.Web.Logging;

namespace Platform.Web.ErrorLog;

/// <summary>
/// Bounded in-memory queue between callers and <see cref="ErrorLogWriter"/>. Writing never waits: when the
/// queue is full the new entry is dropped and counted.
/// </summary>
internal sealed class ErrorLogQueue : IErrorLog
{
    private readonly Channel<ErrorLogEntry> _channel;
    private readonly TimeProvider _time;
    private readonly PlatformService _service;
    private long _dropped;

    public ErrorLogQueue(IOptions<ErrorLogOptions> options, TimeProvider time, PlatformService service)
    {
        // Wait mode makes TryWrite return false when full (DropWrite would report success), so drops are counted.
        _channel = Channel.CreateBounded<ErrorLogEntry>(new BoundedChannelOptions(options.Value.Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
        _time = time;
        _service = service;
    }

    public ChannelReader<ErrorLogEntry> Reader => _channel.Reader;

    public void Record(UnexpectedError unexpectedError)
    {
        ErrorLogEntry entry;
        try
        {
            entry = CreateEntry(unexpectedError);
        }
#pragma warning disable CA1031 // Recording must never throw into the failing request or job.
        catch (Exception)
#pragma warning restore CA1031
        {
            Interlocked.Increment(ref _dropped);
            return;
        }

        if (!_channel.Writer.TryWrite(entry))
        {
            Interlocked.Increment(ref _dropped);
        }
    }

    /// <summary>Returns the entries dropped since the last call and resets the count.</summary>
    public long TakeDropped() => Interlocked.Exchange(ref _dropped, 0);

    private ErrorLogEntry CreateEntry(UnexpectedError error)
    {
        var now = _time.GetUtcNow();
        var exception = error.Exception;

        return new ErrorLogEntry(
            Guid.CreateVersion7(now),
            now,
            _service.Name,
            TraceIdPart(error.TraceId) ?? CurrentTraceId(),
            error.TenantId,
            error.UserId,
            string.IsNullOrWhiteSpace(error.Code) ? GeneralErrorCodes.Unexpected : error.Code,
            error.Method,
            Cut(WithoutQuery(error.Path), ErrorLogEntry.PathMaxLength),
            exception.GetType().FullName ?? exception.GetType().Name,
            Cut(exception.Message, ErrorLogEntry.MessageMaxLength),

            // ToString keeps inner exceptions and their stack traces, which StackTrace alone loses.
            Cut(exception.ToString(), ErrorLogEntry.StackTraceMaxLength));
    }

    private static string CurrentTraceId() =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity
            ? activity.TraceId.ToHexString()
            : ActivityTraceId.CreateRandom().ToHexString();

    /// <summary>
    /// The 32-character trace id, the same in every service and in the logs. A full W3C id
    /// (<c>00-&lt;trace&gt;-&lt;span&gt;-&lt;flags&gt;</c>, as in the response) is cut to it.
    /// </summary>
    private static string? TraceIdPart(string? traceId) =>
        traceId is { Length: 55 } && traceId.StartsWith("00-", StringComparison.Ordinal) && traceId[35] == '-'
            ? traceId[3..35]
            : string.IsNullOrWhiteSpace(traceId) ? null : traceId;

    private static string? WithoutQuery(string? path)
    {
        var end = path?.IndexOfAny(['?', '#']) ?? -1;
        return end < 0 ? path : path![..end];
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
    private static string? Cut(string? value, int maxLength)
    {
        if (value is null || value.Length <= maxLength)
        {
            return value;
        }

        // Never split a surrogate pair.
        var length = char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
        return value[..length];
    }
}
