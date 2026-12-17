using System.Diagnostics.CodeAnalysis;

namespace Platform.SharedKernel.Results;

/// <summary>Immutable description of an expected failure. <see cref="Code"/> is the stable client contract.</summary>
[SuppressMessage("Naming", "CA1716", Justification = "Name fixed by ADR-0004 and docs/errors.md; only C# consumes the platform.")]
public record Error
{
    protected Error(string code, string description, ErrorType type)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(description);
        Code = code;
        Description = description;
        Type = type;
    }

    public string Code { get; }

    public string Description { get; }

    public ErrorType Type { get; }

    public static Error Validation(string code, string description) => new(code, description, ErrorType.Validation);

    public static Error Unauthorized(string code, string description) => new(code, description, ErrorType.Unauthorized);

    public static Error Forbidden(string code, string description) => new(code, description, ErrorType.Forbidden);

    public static Error NotFound(string code, string description) => new(code, description, ErrorType.NotFound);

    public static Error Conflict(string code, string description) => new(code, description, ErrorType.Conflict);

    public static Error BusinessRule(string code, string description) => new(code, description, ErrorType.BusinessRule);
}
