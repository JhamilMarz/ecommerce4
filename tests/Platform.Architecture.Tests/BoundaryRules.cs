using System.CodeDom.Compiler;
using System.Reflection;
using System.Text.RegularExpressions;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Fluent.Conditions;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Platform.Architecture.Tests;

/// <summary>
/// The boundaries of ADR-0001. Rules accept an empty selection because modules may not exist yet;
/// <see cref="BoundaryRulesTests"/> proves against fixtures that each rule does match and detect violations.
/// </summary>
internal static partial class BoundaryRules
{
    private const string MigrationBaseClass = "Microsoft.EntityFrameworkCore.Migrations.Migration";

    public static IArchRule ModulesUseOtherModulesOnlyThroughContracts { get; } =
        Types()
            .That().FollowCustomPredicate(IsModuleImplementation, "are module implementations")
            .Should().FollowCustomCondition(
                type => NotDependOn(
                    type,
                    target => ModuleNamespace.Of(target) is { IsContracts: false } other
                        && other.Module != ModuleNamespace.Of(type)!.Module),
                "depend on other modules only through their .Contracts")
            .WithoutRequiringPositiveResults();

    public static IArchRule BuildingBlocksDoNotDependOnModulesOrHost { get; } =
        Types()
            .That().FollowCustomPredicate(
                type => BuildingBlockNamespace().IsMatch(type.Namespace.FullName),
                "are building blocks")
            .Should().FollowCustomCondition(
                type => NotDependOn(
                    type,
                    target => ModuleOrHostNamespace().IsMatch(target.Namespace?.FullName ?? "")),
                "not depend on Platform.Modules.* or Platform.Host")
            .WithoutRequiringPositiveResults();

    public static IArchRule ContractsDoNotDependOnModuleImplementations { get; } =
        Types()
            .That().FollowCustomPredicate(
                type => ModuleNamespace.Of(type) is { IsContracts: true },
                "are module contracts")
            .Should().FollowCustomCondition(
                type => NotDependOn(type, IsModuleImplementation),
                "not depend on any module implementation")
            .WithoutRequiringPositiveResults();

    public static IArchRule OnlyModuleEntryPointIsPublic { get; } =
        Types()
            .That().FollowCustomPredicate(IsModuleImplementation, "are module implementations")
            .Should().FollowCustomCondition(
                type => new ConditionResult(
                    type,
                    !IsExposed(type) || IsEntryPoint(type) || IsMigration(type),
                    "is public"),
                "not be public, except the <X>Module entry point and EF Core migrations")
            .WithoutRequiringPositiveResults();

    /// <summary>
    /// Modules grant <c>InternalsVisibleTo</c> to the host for the generated mediator (ADR-0004), so the compiler
    /// no longer stops host code from using module internals. This rule does.
    /// </summary>
    /// <param name="isHostCode"><see cref="IsHostCode"/>, or the selection of the fixtures.</param>
    public static IArchRule HostUsesOnlyModuleEntryPoints(Func<IType, bool> isHostCode) =>
        Types()
            .That().FollowCustomPredicate(
                type => isHostCode(type) && !IsGeneratedByMediator(type),
                "are host code")
            .Should().FollowCustomCondition(
                type => NotDependOn(
                    type,
                    target => ModuleNamespace.Of(target) is not null && !IsEntryPoint(target)),
                "use only the <X>Module entry point of a module")
            .WithoutRequiringPositiveResults();

    /// <summary>Selects by assembly: the <c>Program</c> of the host is in the global namespace.</summary>
    public static bool IsHostCode(IType type) =>
        new AssemblyName(type.Assembly.FullName).Name == "Platform.Host";

    private static bool IsGeneratedByMediator(IType type) =>
        type.AttributeInstances.Any(attribute =>
            attribute.Type.FullName == typeof(GeneratedCodeAttribute).FullName
            && attribute.AttributeArguments.Any(argument => argument.Value is "Mediator.SourceGenerator"));

    private static bool IsModuleImplementation(IType type) =>
        ModuleNamespace.Of(type) is { IsContracts: false };

    private static ConditionResult NotDependOn(IType type, Func<IType, bool> isForbidden)
    {
        var offenders = type.Dependencies
            .SelectMany(dependency => dependency.TargetGenericArguments
                .Select(argument => argument.Type)
                .Prepend(dependency.Target))
            .Where(isForbidden)
            .Select(target => target.FullName)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        return new ConditionResult(type, offenders.Count == 0, $"depends on {string.Join(", ", offenders)}");
    }

    /// <summary>
    /// A public type nested in an internal one is not visible outside the assembly, and one nested in a public
    /// type is reported through its parent. The entry point is the only legal public parent, so check it here.
    /// </summary>
    private static bool IsExposed(IType type) =>
        type.Visibility == Visibility.Public
        && (!type.IsNested
            || type.FullName.StartsWith(EntryPointName(type) + "+", StringComparison.Ordinal));

    private static bool IsEntryPoint(IType type) => type.FullName == EntryPointName(type);

    private static string EntryPointName(IType type)
    {
        var module = ModuleNamespace.Of(type)!.Module;

        return $"Platform.Modules.{module}.{module}Module";
    }

    private static bool IsMigration(IType type) =>
        type is Class @class && @class.InheritedClasses.Any(parent => parent.FullName == MigrationBaseClass);

    // Everything that is not a module or the host counts, so new building blocks are covered automatically.
    [GeneratedRegex(@"^Platform\.(?!(Modules|Host)(\.|$))")]
    private static partial Regex BuildingBlockNamespace();

    [GeneratedRegex(@"^Platform\.(Modules|Host)(\.|$)")]
    private static partial Regex ModuleOrHostNamespace();
}
