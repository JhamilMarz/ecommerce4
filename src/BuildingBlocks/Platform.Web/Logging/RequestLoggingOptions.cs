namespace Platform.Web.Logging;

/// <summary>Request logging settings, bound from the <c>Platform:RequestLogging</c> section.</summary>
public sealed class RequestLoggingOptions
{
    internal const string SectionName = "Platform:RequestLogging";

    /// <summary>A request that takes longer than this logs one warning.</summary>
    public TimeSpan SlowRequestThreshold { get; set; } = TimeSpan.FromSeconds(1);
}
