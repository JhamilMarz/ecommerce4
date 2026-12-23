using System.Text.RegularExpressions;
using ArchUnitNET.Domain;

namespace Platform.Architecture.Tests;

/// <summary>Where a type sits in the module layout, derived from its namespace.</summary>
internal sealed partial record ModuleNamespace(string Module, bool IsContracts)
{
    /// <summary>Returns <c>null</c> when the type does not belong to a module.</summary>
    public static ModuleNamespace? Of(IType type)
    {
        // A type parameter belongs to no module. ArchUnitNET can resolve the T of a generic method to the T of a
        // method of the same shape in another module. Real type arguments are types of their own, still checked.
        if (type is GenericParameter)
        {
            return null;
        }

        // ArchUnitNET gives no namespace to the open type parameter of a generic base class.
        var match = Pattern().Match(type.Namespace?.FullName ?? "");

        return match.Success
            ? new ModuleNamespace(match.Groups["module"].Value, match.Groups["contracts"].Success)
            : null;
    }

    [GeneratedRegex(@"^Platform\.Modules\.(?<module>[^.]+)(?<contracts>\.Contracts(\.|$))?")]
    private static partial Regex Pattern();
}
