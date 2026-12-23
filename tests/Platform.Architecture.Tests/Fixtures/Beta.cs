// Fixture module for BoundaryRulesTests: the target of cross-module dependencies, never executed.
using FluentValidation;

namespace Platform.Modules.Beta
{
    internal sealed class BetaService;

    // Compliant: the same generic extension method shape as AlphaRules.
    internal static class BetaRules
    {
        public static IRuleBuilderOptions<T, string> RequiredName<T>(this IRuleBuilder<T, string> rule) =>
            rule.NotEmpty().MaximumLength(100);
    }
}

namespace Platform.Modules.Beta.Contracts
{
    public sealed record BetaCreated(Guid Id);
}
