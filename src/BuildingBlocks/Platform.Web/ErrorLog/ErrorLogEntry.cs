namespace Platform.Web.ErrorLog;

/// <summary>One row of <c>diagnostics.error_log</c>; see docs/errors.md.</summary>
internal sealed record ErrorLogEntry(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Service,
    string TraceId,
    Guid? TenantId,
    Guid? UserId,
    string Code,
    string? Method,
    string? Path,
    string ExceptionType,
    string Message,
    string StackTrace)
{
    public const int MessageMaxLength = 4000;
    public const int StackTraceMaxLength = 16000;
    public const int PathMaxLength = 2048;
}
