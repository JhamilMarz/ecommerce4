namespace Platform.Web.ErrorLog;

/// <summary>
/// What the caller knows about an unexpected error. The error log adds the id, the time and the service.
/// </summary>
/// <param name="Code">Error code, for example <c>GENERAL.UNEXPECTED</c>.</param>
/// <param name="Exception">The failure.</param>
public sealed record UnexpectedError(string Code, Exception Exception)
{
    /// <summary>
    /// W3C trace id: the 32-character trace id, or the full id (stored as its trace id part). Defaults to the
    /// current activity, or a new id when there is none.
    /// </summary>
    public string? TraceId { get; init; }

    /// <summary>Tenant, when known.</summary>
    public Guid? TenantId { get; init; }

    /// <summary>User, when known.</summary>
    public Guid? UserId { get; init; }

    /// <summary>HTTP method, when the error happened during a request.</summary>
    public string? Method { get; init; }

    /// <summary>Request path, when the error happened during a request. The query string is removed.</summary>
    public string? Path { get; init; }
}
