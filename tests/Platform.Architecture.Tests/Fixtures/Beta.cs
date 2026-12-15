// Fixture module for BoundaryRulesTests: the target of cross-module dependencies, never executed.
namespace Platform.Modules.Beta
{
    internal sealed class BetaService;
}

namespace Platform.Modules.Beta.Contracts
{
    public sealed record BetaCreated(Guid Id);
}
