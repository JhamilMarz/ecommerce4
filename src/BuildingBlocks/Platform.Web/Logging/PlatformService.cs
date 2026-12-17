using Microsoft.Extensions.Logging;

namespace Platform.Web.Logging;

/// <summary>
/// Identity of the running service and the single source of its name: <c>Platform:ServiceName</c> when
/// configured, otherwise the host application name.
/// </summary>
public sealed class PlatformService
{
    internal const string NameKey = "Platform:ServiceName";

    private static readonly Func<ILogger, string, IDisposable?> _scope =
        LoggerMessage.DefineScope<string>("Service:{Service}");

    internal PlatformService(string name) => Name = name;

    /// <summary>Service name.</summary>
    public string Name { get; }

    /// <summary>
    /// Opens the <c>Service</c> log scope. Requests get it from the pipeline; background services call this
    /// around their work and dispose the result.
    /// </summary>
    public IDisposable? BeginLogScope(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        return _scope(logger, Name);
    }
}
