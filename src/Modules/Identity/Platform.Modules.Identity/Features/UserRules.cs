using System.Buffers;
using System.Text.RegularExpressions;
using FluentValidation;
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
    private const int TimeZoneMaxLength = 64;

    // Besides control characters. Names go into emails and pages, and Keycloak rejects all of these.
    private static readonly SearchValues<char> _prohibitedInNames =
        SearchValues.Create("<>&\"!#$%()*/;=?[\\]^{|}~§\u2028\u2029");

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
            .Must(static locale => locale is "es" or "en").WithErrorCode(ValidationErrorCodes.Invalid);

    public static IRuleBuilderOptions<T, string> RequiredTimeZone<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .Must(IsValidTimeZone).WithErrorCode(ValidationErrorCodes.Invalid);

    private static bool IsValidPersonName(string name) =>
        !name.Any(char.IsControl) && !name.AsSpan().ContainsAny(_prohibitedInNames);

    // Same rule as the settings of a tenant: an IANA id, written exactly as in the time zone data of the server,
    // without the pseudo zones that some servers have there.
    private static bool IsValidTimeZone(string timeZone) =>
        timeZone.Length <= TimeZoneMaxLength
        && TimeZonePattern().IsMatch(timeZone)
        && timeZone is not ("localtime" or "posixrules")
        && !timeZone.StartsWith("posix/", StringComparison.Ordinal)
        && !timeZone.StartsWith("right/", StringComparison.Ordinal)
        && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var found)
        && found.HasIanaId
        && found.Id == timeZone;

    // The email is the username too, so only ASCII and few signs. A domain needs a dot.
    [GeneratedRegex(
        @"^(?=[^@]{1,64}@)[A-Za-z0-9_+-]+(\.[A-Za-z0-9_+-]+)*"
            + @"@[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    // .NET looks an id up as a file path, so it also finds "America//La_Paz".
    [GeneratedRegex(@"^[A-Za-z0-9_+-]+(/[A-Za-z0-9_+-]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimeZonePattern();
}
