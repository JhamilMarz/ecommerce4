using Microsoft.Extensions.Logging;

namespace Platform.Web.Logging;

/// <summary>
/// Keeps request paths and query strings, which can carry personal data, out of what ASP.NET Core logs, at every
/// level. It drops each framework entry that has one of them in its state ("Request starting/finished", route
/// matching, parameter binding failures) and the scope hosting opens around every request with
/// <c>RequestPath</c>. The framework has no switch for these, and silencing the hosting category instead would stop
/// hosting from continuing the caller's trace.
/// </summary>
internal sealed class PathFreeLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    private const string FrameworkPrefix = "Microsoft.AspNetCore.";
    private const string HostingCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";
    private const string BadRequestsCategory = "Microsoft.AspNetCore.Server.Kestrel.BadRequests";

    // SourceValue is the query, route or header text that could not be bound.
    private static readonly string[] _requestValues = ["Path", "QueryString", "SourceValue"];

    // Kestrel's "message" quotes the request line or header it rejected; the entry's exception repeats it.
    private static readonly string[] _badRequestValues = ["message"];

    public ILogger CreateLogger(string categoryName)
    {
        var logger = inner.CreateLogger(categoryName);
        return categoryName.StartsWith(FrameworkPrefix, StringComparison.Ordinal)
            ? new PathFreeLogger(
                logger,
                categoryName == BadRequestsCategory ? _badRequestValues : _requestValues,
                dropScopes: categoryName == HostingCategory)
            : logger;
    }

    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

    public void Dispose() => inner.Dispose();

    private sealed class PathFreeLogger(ILogger inner, string[] dropped, bool dropScopes) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => dropScopes ? null : inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!HasRequestData(state))
            {
                inner.Log(logLevel, eventId, state, exception, formatter);
            }
        }

        // By the names of the values, not by event id: every framework message that has one is covered.
        private bool HasRequestData<TState>(TState state)
        {
            if (state is not IReadOnlyList<KeyValuePair<string, object?>> values)
            {
                return false;
            }

            // By index: some of these states have no cheap enumerator.
            for (var index = 0; index < values.Count; index++)
            {
                if (dropped.Contains(values[index].Key))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
