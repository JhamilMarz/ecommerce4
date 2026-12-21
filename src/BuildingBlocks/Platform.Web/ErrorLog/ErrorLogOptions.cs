namespace Platform.Web.ErrorLog;

/// <summary>Error log queue settings, bound from the <c>Platform:ErrorLog</c> section and validated at startup.</summary>
public sealed class ErrorLogOptions
{
    internal const string SectionName = "Platform:ErrorLog";

    /// <summary>Entries the queue holds; new entries are dropped when it is full.</summary>
    public int Capacity { get; set; } = 1000;

    /// <summary>Entries stored at once; a full batch is stored without waiting for the interval.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>Longest time an entry waits in the queue; also the minimum time between drop warnings.</summary>
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(2);

    internal static bool IsValid(ErrorLogOptions options) =>
        options.Capacity > 0
        && options.BatchSize > 0
        && options.BatchSize <= options.Capacity
        && options.FlushInterval > TimeSpan.Zero;
}
