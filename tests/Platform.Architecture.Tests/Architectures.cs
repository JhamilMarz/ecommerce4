using System.Reflection;
using ArchUnitNET.Loader;

namespace Platform.Architecture.Tests;

internal static class Architectures
{
    private static readonly Assembly _testAssembly = typeof(Architectures).Assembly;

    /// <summary>The assemblies built from src/, copied next to the tests by the project reference glob.</summary>
    public static IReadOnlyList<Assembly> PlatformAssemblies { get; } =
    [
        .. Directory.EnumerateFiles(AppContext.BaseDirectory, "Platform.*.dll")
            .Where(path => Path.GetFileNameWithoutExtension(path) != _testAssembly.GetName().Name)
            .Select(Assembly.LoadFrom),
    ];

    public static ArchUnitNET.Domain.Architecture Platform { get; } =
        new ArchLoader().LoadAssemblies([.. PlatformAssemblies]).Build();

    /// <summary>
    /// The whole test assembly, loaded the same way as the real code: loading by namespace drops nested types.
    /// </summary>
    public static ArchUnitNET.Domain.Architecture Fixtures { get; } =
        new ArchLoader().LoadAssemblies(_testAssembly).Build();
}
