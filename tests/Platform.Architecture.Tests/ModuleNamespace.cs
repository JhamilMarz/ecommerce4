using System.Text.RegularExpressions;
using ArchUnitNET.Domain;

namespace Platform.Architecture.Tests;

/// <summary>Where a type sits in the module layout, derived from its namespace.</summary>
internal sealed partial record ModuleNamespace(string Module, bool IsContracts)
{
    /// <summary>Returns <c>null</c> when the type does not belong to a module.</summary>
    public static ModuleNamespace? Of(IType type)
    {
        // ArchUnitNET gives no namespace to the open type parameter of a generic base class.
        var match = Pattern().Match(type.Namespace?.FullName ?? "");

        return match.Success
            ? new ModuleNamespace(match.Groups["module"].Value, match.Groups["contracts"].Success)
            : null;
    }

    [GeneratedRegex(@"^Platform\.Modules\.(?<module>[^.]+)(?<contracts>\.Contracts(\.|$))?")]
    private static partial Regex Pattern();
}
