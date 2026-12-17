using System.Reflection;
using System.Text.RegularExpressions;
using Platform.SharedKernel.Results;

namespace Platform.SharedKernel.Tests.Results;

public partial class ErrorCodesTests
{
    [Fact]
    public void Codes_AreDefinedOnce()
    {
        var codes = DefinedCodes();

        Assert.Equal(codes.Count, codes.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Codes_MatchGenericCodesInDocs()
    {
        var docs = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "errors.md"));
        var section = docs[docs.IndexOf("## Generic codes", StringComparison.Ordinal)..];
        section = section[..section.IndexOf("\n## ", 3, StringComparison.Ordinal)];
        var documented = CodePattern().Matches(section).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal);

        Assert.Equal(DefinedCodes().Order(StringComparer.Ordinal), documented);
    }

    private static List<string> DefinedCodes() =>
        [.. new[] { typeof(GeneralErrorCodes), typeof(ValidationErrorCodes) }
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)];

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Platform.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [GeneratedRegex(@"\b(?:GENERAL|VALIDATION)\.[A-Z_]+\b")]
    private static partial Regex CodePattern();
}
