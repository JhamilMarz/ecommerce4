// Fixture host code for BoundaryRulesTests: compliant and violating types, never executed.
using System.CodeDom.Compiler;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Alpha;
using Platform.Modules.Alpha.Contracts;

namespace Platform.Host;

internal static class UsesEntryPoint
{
    public static string Run() => "value".Echo() + typeof(AlphaModule).Name;
}

// Compliant: the generated mediator names every message and handler.
[GeneratedCode("Mediator.SourceGenerator", "3.0.0.0")]
internal static class GeneratedMediator
{
    public static object Run() => new AlphaService();
}

[GeneratedCode("Other.SourceGenerator", "1.0.0.0")]
internal sealed record GeneratedByOther(AlphaService Service);

internal sealed record UsesModuleInternal(AlphaService Service);

internal sealed record UsesContracts(AlphaCreated Event);

internal static class UsesModuleInLambda
{
    public static Func<object> Create() => () => new AlphaService();
}

internal static class UsesModuleAsTypeArgument
{
    public static void Run(IServiceCollection services) => services.AddScoped<AlphaService>();
}

internal static class UsesModuleAsTypeOf
{
    public static Type Run() => typeof(AlphaService);
}
