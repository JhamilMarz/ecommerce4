// Fixture module for BoundaryRulesTests: compliant and violating types, never executed.
using FluentValidation;
using Microsoft.EntityFrameworkCore.Migrations;
using Platform.Modules.Beta;
using Platform.Modules.Beta.Contracts;

namespace Platform.Modules.Alpha
{
    public static class AlphaModule
    {
        // Compliant: the compiler emits a public nested type for the extension block.
        extension(string value)
        {
            public string Echo() => value;
        }

        // Violation: visible outside the assembly through the entry point.
        public sealed class PublicNested;
    }

    internal sealed class AlphaService
    {
        // Compliant: not visible outside the assembly because the parent is internal.
        public sealed record Nested(int Value);
    }

    internal sealed record UsesBetaContracts(BetaCreated Event, AlphaService Service);

    public sealed class CreateAlpha : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }
    }

    // Compliant: ArchUnitNET reports the open T of AbstractValidator<T> as a dependency without a namespace.
    internal sealed class AlphaValidator : AbstractValidator<AlphaService>;

    internal sealed record UsesBetaAsField(BetaService Service);

    internal sealed record UsesBetaAsGenericArgument(IReadOnlyList<BetaService> Services);

    internal static class UsesBetaInAsyncBody
    {
        public static async Task<string> RunAsync()
        {
            await Task.Yield();

            return new BetaService().ToString()!;
        }
    }

    internal static class UsesBetaInLambda
    {
        public static Func<object> Create() => () => new BetaService();
    }

    internal static class UsesBetaInNestedType
    {
        internal sealed record Nested(BetaService Service);
    }

    // Compliant: ArchUnitNET 0.13.5 confuses T with the one of the same method shape in Beta.
    internal static class AlphaRules
    {
        public static IRuleBuilderOptions<T, string> RequiredName<T>(this IRuleBuilder<T, string> rule) =>
            rule.NotEmpty().MaximumLength(100);
    }

    public sealed class PublicService;

    public interface IPublicInterface;

    // Violation: the entry point name of another module.
    public static class BetaModule;
}

namespace Platform.Modules.Alpha.Features
{
    // Violation: the entry point must be at the module root.
    public static class AlphaModule;
}

namespace Platform.Modules.Alpha.Contracts
{
    public sealed record AlphaCreated(Guid Id, BetaCreated Cause);

    internal sealed record UsesOwnImplementation(AlphaService Service);

    internal sealed record UsesOtherImplementation(BetaService Service);
}
