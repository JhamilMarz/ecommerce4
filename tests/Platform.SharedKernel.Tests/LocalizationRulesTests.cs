namespace Platform.SharedKernel.Tests;

public sealed class LocalizationRulesTests
{
    [Theory]
    [InlineData("es", true)]
    [InlineData("en", true)]
    [InlineData("fr", false)]
    [InlineData("ES", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSupported_Locale_AcceptsOnlyEsAndEn(string? locale, bool expected) =>
        Assert.Equal(expected, Locales.IsSupported(locale));

    [Theory]
    [InlineData("America/La_Paz", true)]
    [InlineData("UTC", true)]
    [InlineData("America/Nowhere", false)]
    [InlineData("America//La_Paz", false)]
    [InlineData("posix/America/La_Paz", false)]
    [InlineData("localtime", false)]
    [InlineData(null, false)]
    public void IsValidId_TimeZone_AcceptsOnlyIanaIds(string? timeZone, bool expected) =>
        Assert.Equal(expected, TimeZones.IsValidId(timeZone));
}
