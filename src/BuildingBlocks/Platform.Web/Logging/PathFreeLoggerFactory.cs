using Microsoft.Extensions.Logging;

namespace Platform.Web.Logging;

/// <summary>
/// Drops the scope ASP.NET Core hosting opens around every request. It puts the concrete <c>RequestPath</c>,
/// which can carry personal data, on every line of the request, and hosting has no switch to turn it off.
/// Silencing the whole category instead would stop hosting from continuing the caller's trace.
/// </summary>
internal sealed class PathFreeLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    private const string HostingCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";

    public ILogger CreateLogger(string categoryName)
    {
        var logger = inner.CreateLogger(categoryName);
        return categoryName == HostingCategory ? new ScopelessLogger(logger) : logger;
    }

    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

    public void Dispose() => inner.Dispose();

    private sealed class ScopelessLogger(ILogger inner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
