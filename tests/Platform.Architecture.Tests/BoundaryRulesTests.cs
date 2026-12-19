using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.xUnitV3;

namespace Platform.Architecture.Tests;

public sealed class BoundaryRulesTests
{
    [Fact]
    public void Should_LoadSourceAssemblies_When_DiscoveringPlatform()
    {
        var names = Architectures.PlatformAssemblies.Select(assembly => assembly.GetName().Name).ToList();

        Assert.Contains("Platform.SharedKernel", names);
        Assert.Contains("Platform.Host", names);
    }

    [Fact]
    public void Should_Hold_When_ModulesUseOtherModules() =>
        BoundaryRules.ModulesUseOtherModulesOnlyThroughContracts.Check(Architectures.Platform);

    [Fact]
    public void Should_Hold_When_BuildingBlocksDeclareDependencies() =>
        BoundaryRules.BuildingBlocksDoNotDependOnModulesOrHost.Check(Architectures.Platform);

    [Fact]
    public void Should_Hold_When_ContractsDeclareDependencies() =>
        BoundaryRules.ContractsDoNotDependOnModuleImplementations.Check(Architectures.Platform);

    [Fact]
    public void Should_Hold_When_ModulesExposeTypes() =>
        BoundaryRules.OnlyModuleEntryPointIsPublic.Check(Architectures.Platform);

    [Fact]
    public void Should_Hold_When_HostUsesModules() =>
        BoundaryRules.HostUsesOnlyModuleEntryPoints(BoundaryRules.IsHostCode).Check(Architectures.Platform);

    /// <summary>The rule accepts an empty selection, so prove that it does select the host.</summary>
    [Fact]
    public void Should_SelectOnlyHostAssembly_When_SelectingHostCode()
    {
        var selected = Architectures.Platform.Types.Where(BoundaryRules.IsHostCode).Select(type => type.FullName).ToList();

        Assert.Contains("Program", selected);
        Assert.DoesNotContain("Platform.Web.PlatformWebExtensions", selected);
    }

    [Fact]
    public void Should_Fail_When_HostUsesModuleInternals() =>
        AssertDetects(
            BoundaryRules.HostUsesOnlyModuleEntryPoints(type => type.Namespace.FullName == "Platform.Host"),
            "use only the <X>Module entry point of a module",
            "Platform.Host.GeneratedByOther",
            "Platform.Host.UsesContracts",
            "Platform.Host.UsesModuleAsTypeArgument",
            "Platform.Host.UsesModuleAsTypeOf",
            "Platform.Host.UsesModuleInLambda",
            "Platform.Host.UsesModuleInternal");

    [Fact]
    public void Should_Fail_When_ModuleUsesAnotherModuleImplementation() =>
        AssertDetects(
            BoundaryRules.ModulesUseOtherModulesOnlyThroughContracts,
            "depend on other modules only through their .Contracts",
            "Platform.Modules.Alpha.UsesBetaInAsyncBody",
            "Platform.Modules.Alpha.UsesBetaInLambda",
            "Platform.Modules.Alpha.UsesBetaInNestedType+Nested",
            "Platform.Modules.Alpha.UsesBetaAsField",
            "Platform.Modules.Alpha.UsesBetaAsGenericArgument");

    [Fact]
    public void Should_Fail_When_BuildingBlockUsesModuleOrHost() =>
        AssertDetects(
            BoundaryRules.BuildingBlocksDoNotDependOnModulesOrHost,
            "not depend on Platform.Modules.* or Platform.Host",
            "Platform.FixtureBlock.UsesModule",
            "Platform.FixtureBlock.UsesModuleContracts",
            "Platform.FixtureBlock.UsesHost");

    [Fact]
    public void Should_Fail_When_ContractsUseModuleImplementation() =>
        AssertDetects(
            BoundaryRules.ContractsDoNotDependOnModuleImplementations,
            "not depend on any module implementation",
            "Platform.Modules.Alpha.Contracts.UsesOwnImplementation",
            "Platform.Modules.Alpha.Contracts.UsesOtherImplementation");

    [Fact]
    public void Should_Fail_When_ModuleExposesTypeOtherThanEntryPoint() =>
        AssertDetects(
            BoundaryRules.OnlyModuleEntryPointIsPublic,
            "not be public, except the <X>Module entry point and EF Core migrations",
            "Platform.Modules.Alpha.AlphaModule+PublicNested",
            "Platform.Modules.Alpha.PublicService",
            "Platform.Modules.Alpha.IPublicInterface",
            "Platform.Modules.Alpha.Features.AlphaModule",
            "Platform.Modules.Alpha.BetaModule");

    /// <summary>
    /// The exact match also proves that the compliant fixtures are accepted.
    /// </summary>
    private static void AssertDetects(IArchRule rule, string ruleDescription, params string[] violatingTypes)
    {
        var detected = rule.Evaluate(Architectures.Fixtures)
            .Where(result => !result.Passed)
            .Select(result => ((IType)result.EvaluatedObject).FullName);

        Assert.Equal(violatingTypes.Order(StringComparer.Ordinal), detected.Order(StringComparer.Ordinal));

        var failure = Assert.Throws<FailedArchRuleException>(() => rule.Check(Architectures.Fixtures));

        Assert.Contains(ruleDescription, failure.Message, StringComparison.Ordinal);
        Assert.All(violatingTypes, type => Assert.Contains(type, failure.Message, StringComparison.Ordinal));
    }
}
