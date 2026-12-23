namespace Platform.SharedKernel;

/// <summary>The languages of ADR-0008.</summary>
public static class Locales
{
    /// <summary>True for a supported language code, written exactly so.</summary>
    public static bool IsSupported(string? locale) => locale is "es" or "en";
}
