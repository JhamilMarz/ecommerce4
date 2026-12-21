using System.Text.RegularExpressions;

namespace Platform.Auth;

/// <summary>Format of a permission name: <c>&lt;module&gt;.&lt;resource&gt;.&lt;action&gt;</c>, lowercase.</summary>
internal static partial class PermissionName
{
    public static bool IsValid(string? permission) => permission is not null && Pattern().IsMatch(permission);

    public static void ThrowIfInvalid(string? permission, string paramName)
    {
        ArgumentNullException.ThrowIfNull(permission, paramName);
        if (!IsValid(permission))
        {
            throw new ArgumentException(
                "Permission must match <module>.<resource>.<action> in lowercase.", paramName);
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
