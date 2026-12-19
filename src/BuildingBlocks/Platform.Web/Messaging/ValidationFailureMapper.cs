using System.Text.Json;
using System.Text.RegularExpressions;
using FluentValidation.Results;
using Platform.SharedKernel.Results;

namespace Platform.Web.Messaging;

/// <summary>Translates a FluentValidation failure into the field name and code of docs/errors.md.</summary>
internal static partial class ValidationFailureMapper
{
    /// <summary>
    /// Without an explicit code, FluentValidation sets the validator name as code. An explicit code is kept
    /// when it has a dot, as every platform code does.
    /// </summary>
    public static string CodeFor(ValidationFailure failure) => failure.ErrorCode switch
    {
        "NotEmptyValidator" or "NotNullValidator" => ValidationErrorCodes.Required,
        "MaximumLengthValidator" => ValidationErrorCodes.MaxLength,
        "EmailValidator" or "RegularExpressionValidator" => ValidationErrorCodes.InvalidFormat,
        "GreaterThanValidator" or "GreaterThanOrEqualValidator"
            or "LessThanValidator" or "LessThanOrEqualValidator"
            or "InclusiveBetweenValidator" or "ExclusiveBetweenValidator" => ValidationErrorCodes.OutOfRange,
        { } code when code.Contains('.', StringComparison.Ordinal) => code,
        _ => ValidationErrorCodes.Invalid,
    };

    /// <summary>The property path in camelCase, e.g. <c>address.street</c> or <c>items[0].name</c>.</summary>
    public static string FieldFor(ValidationFailure failure) =>
        PathSegment().Replace(
            failure.PropertyName ?? string.Empty,
            static segment => segment.Value[0] == '['
                ? segment.Value
                : JsonNamingPolicy.CamelCase.ConvertName(segment.Value));

    // An indexer, kept as it is, or a property name.
    [GeneratedRegex(@"\[[^\]]*\]|[^.\[\]]+")]
    private static partial Regex PathSegment();
}
