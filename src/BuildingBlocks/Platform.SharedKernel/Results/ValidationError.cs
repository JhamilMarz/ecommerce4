using System.Collections.ObjectModel;

namespace Platform.SharedKernel.Results;

/// <summary>Validation failure with field-level codes (field → list of <c>VALIDATION.*</c> codes).</summary>
public sealed record ValidationError : Error
{
    public ValidationError(IReadOnlyDictionary<string, IReadOnlyList<string>> errors)
        : base(GeneralErrorCodes.Validation, "One or more validation errors occurred.", ErrorType.Validation)
    {
        ArgumentNullException.ThrowIfNull(errors);
        Errors = new ReadOnlyDictionary<string, IReadOnlyList<string>>(
            errors.ToDictionary(e => e.Key, e => (IReadOnlyList<string>)[.. e.Value], StringComparer.Ordinal));
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Errors { get; }
}
