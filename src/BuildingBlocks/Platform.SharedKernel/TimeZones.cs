using System.Text.RegularExpressions;

namespace Platform.SharedKernel;

/// <summary>The time zones of ADR-0008: IANA ids.</summary>
public static partial class TimeZones
{
    /// <summary>The longest id accepted.</summary>
    public const int MaxLength = 64;

    /// <summary>
    /// True for an IANA time zone id, written exactly as in the time zone data of the server. The pseudo zones that
    /// some servers have there (<c>localtime</c>, <c>posix/...</c>) are not IANA ids.
    /// </summary>
    public static bool IsValidId(string? timeZone) =>
        timeZone is { Length: <= MaxLength }
        && IdPattern().IsMatch(timeZone)
        && timeZone is not ("localtime" or "posixrules")
        && !timeZone.StartsWith("posix/", StringComparison.Ordinal)
        && !timeZone.StartsWith("right/", StringComparison.Ordinal)
        && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var found)
        && found.HasIanaId
        && found.Id == timeZone;

    // .NET looks an id up as a file path, so it also finds "America//La_Paz".
    [GeneratedRegex(@"^[A-Za-z0-9_+-]+(/[A-Za-z0-9_+-]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
