// Fixture building block and host for BoundaryRulesTests, never executed.
using FluentValidation;
using Platform.Host;
using Platform.Modules.Beta;
using Platform.Modules.Beta.Contracts;

namespace Platform.FixtureBlock
{
    internal sealed class BlockService;

    internal sealed record UsesOwnBlock(BlockService Service);

    // Compliant: ArchUnitNET reports the open T of AbstractValidator<T> as a dependency without a namespace.
    internal sealed class BlockValidator : AbstractValidator<BlockService>;

    internal sealed record UsesModule(BetaService Service);

    internal sealed record UsesModuleContracts(BetaCreated Event);

    internal sealed record UsesHost(HostService Service);
}

namespace Platform.Host
{
    internal sealed class HostService;
}
