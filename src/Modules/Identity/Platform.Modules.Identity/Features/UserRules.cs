using System.Buffers;
using System.Text.RegularExpressions;
using FluentValidation;
using Platform.SharedKernel;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features;

/// <summary>
/// The rules of the user data, shared by the features that receive it. They are at least as strict as the user
/// profile of Keycloak: what only Keycloak rejects would end as an unexpected error. The validator stops at the
/// first failing rule of a field (<see cref="CascadeMode.Stop"/>).
/// </summary>
internal static partial class UserRules
{
    private const int EmailMaxLength = 254;
    private const int NameMaxLength = 255;

    // Besides control characters. Names go into emails and pages, and Keycloak rejects the first line. The second one
    // can disguise a name: zero-width space and bidirectional embeddings, overrides and isolates. The zero-width
    // joiners (U+200C, U+200D) stay: some languages need them.
    private static readonly SearchValues<char> _prohibitedInNames = SearchValues.Create(
        "<>&\"!#$%()*/;=?[\\]^{|}~§\u2028\u2029"
        + "\u200B\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069");

    public static IRuleBuilderOptions<T, string> RequiredEmail<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .MaximumLength(EmailMaxLength)
            .Must(static email => EmailPattern().IsMatch(email)).WithErrorCode(ValidationErrorCodes.InvalidFormat);

    public static IRuleBuilderOptions<T, string> RequiredPersonName<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .MaximumLength(NameMaxLength)
            .Must(IsValidPersonName).WithErrorCode(ValidationErrorCodes.InvalidFormat);

    /// <summary>The languages of ADR-0008.</summary>
    public static IRuleBuilderOptions<T, string> RequiredLocale<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .Must(Locales.IsSupported).WithErrorCode(ValidationErrorCodes.Invalid);

    public static IRuleBuilderOptions<T, string> RequiredTimeZone<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .Must(TimeZones.IsValidId).WithErrorCode(ValidationErrorCodes.Invalid);

    private static bool IsValidPersonName(string name) =>
        !name.Any(char.IsControl) && !name.AsSpan().ContainsAny(_prohibitedInNames);

    // The email is the username too, so only ASCII and few signs. A domain needs a dot.
    [GeneratedRegex(
        @"^(?=[^@]{1,64}@)[A-Za-z0-9_+-]+(\.[A-Za-z0-9_+-]+)*"
            + @"@[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();
}
