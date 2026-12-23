using Platform.Modules.Tenants.Domain;

namespace Platform.Modules.Tenants.Tests;

public sealed class TenantTests
{
    [Fact]
    public void Create_ValidValues_ReturnsActiveTenantInUtc()
    {
        var createdAt = new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.FromHours(-4));

        var tenant = Create(createdAt: createdAt);

        Assert.Equal(TenantStatus.Active, tenant.Status);
        Assert.Equal(createdAt, tenant.CreatedAt);
        Assert.Equal(TimeSpan.Zero, tenant.CreatedAt.Offset);
    }

    [Fact]
    public void Suspend_Twice_StaysSuspended()
    {
        var tenant = Create();

        tenant.Suspend();
        tenant.Suspend();

        Assert.Equal(TenantStatus.Suspended, tenant.Status);
    }

    [Fact]
    public void Activate_Twice_StaysActive()
    {
        var tenant = Create();
        tenant.Suspend();

        tenant.Activate();
        tenant.Activate();

        Assert.Equal(TenantStatus.Active, tenant.Status);
    }

    [Fact]
    public void Create_EmptyId_Throws() => Assert.Throws<ArgumentException>(() => Create(id: Guid.Empty));

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("Acme")]
    [InlineData("ac-me")]
    [InlineData("abcdefghijklmnopqrstuvwxyz01234")]
    public void Create_InvalidKey_Throws(string key) => Assert.Throws<ArgumentException>(() => Create(key: key));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyName_Throws(string name) => Assert.Throws<ArgumentException>(() => Create(name: name));

    [Fact]
    public void Create_TooLongName_Throws() =>
        Assert.Throws<ArgumentException>(() => Create(name: new string('a', Tenant.NameMaxLength + 1)));

    [Theory]
    [InlineData("Ac\0me")]
    [InlineData("Ac\nme")]
    [InlineData("Ac\u007fme")]
    [InlineData("Ac\u0085me")]
    public void Create_ControlCharacterInName_Throws(string name) =>
        Assert.Throws<ArgumentException>(() => Create(name: name));

    [Theory]
    [InlineData("<Acme")]
    [InlineData("Acme>")]
    [InlineData("Acme & Co")]
    public void Create_MarkupCharacterInName_Throws(string name) =>
        Assert.Throws<ArgumentException>(() => Create(name: name));

    [Fact]
    public void ChangeSettings_ValidValues_ReplacesThem()
    {
        var tenant = Create();

        tenant.ChangeSettings("en", "America/Sao_Paulo", "BRL", "EUR");

        Assert.Equal(
            ("en", "America/Sao_Paulo", "BRL", "EUR"),
            (tenant.Locale, tenant.TimeZone, tenant.LocalCurrency, tenant.ReferenceCurrency));
    }

    [Theory]
    [InlineData("", "America/La_Paz", "BOB", "USD")]
    [InlineData("es", "", "BOB", "USD")]
    [InlineData("es", "America/La_Paz", "bob", "USD")]
    [InlineData("es", "America/La_Paz", "BOB", "US")]
    public void ChangeSettings_InvalidValue_ThrowsAndChangesNothing(
        string locale,
        string timeZone,
        string localCurrency,
        string referenceCurrency)
    {
        var tenant = Create();

        Assert.Throws<ArgumentException>(
            () => tenant.ChangeSettings(locale, timeZone, localCurrency, referenceCurrency));
        Assert.Equal("es", tenant.Locale);
        Assert.Equal("BOB", tenant.LocalCurrency);
    }

    [Theory]
    [InlineData("America/La_Paz", true)]
    [InlineData("America/Argentina/Buenos_Aires", true)]
    [InlineData("UTC", true)]
    [InlineData("SA Western Standard Time", false)]
    [InlineData("America/Nowhere", false)]
    [InlineData("America//La_Paz", false)]
    [InlineData("america/la_paz", false)]
    [InlineData("posix/America/La_Paz", false)]
    [InlineData("right/America/La_Paz", false)]
    [InlineData("localtime", false)]
    [InlineData("posixrules", false)]
    [InlineData("../zoneinfo/America/La_Paz", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidTimeZone_Value_AcceptsOnlyIanaIds(string? timeZone, bool expected) =>
        Assert.Equal(expected, Tenant.IsValidTimeZone(timeZone));

    internal static Tenant Create(
        Guid? id = null,
        string key = "acme",
        string name = "Acme",
        DateTimeOffset? createdAt = null) =>
        Tenant.Create(
            id ?? Guid.NewGuid(),
            key,
            name,
            "es",
            "America/La_Paz",
            "BOB",
            "USD",
            createdAt ?? new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
}
