namespace Platform.SharedKernel.Results;

/// <summary>Kind of failure; decides the HTTP status (see docs/errors.md).</summary>
public enum ErrorType
{
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    BusinessRule,

    /// <summary>Bugs and infrastructure failures; raised as exceptions, never created by handlers.</summary>
    Unexpected,
}
