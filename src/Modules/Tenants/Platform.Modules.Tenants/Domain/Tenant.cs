using Platform.MultiTenancy;
using Platform.SharedKernel;

namespace Platform.Modules.Tenants.Domain;

/// <summary>
/// A tenant of the platform. A broken rule is a bug and throws <see cref="ArgumentException"/>: validators reject
/// bad input before it gets here.
/// </summary>
internal sealed class Tenant
{
    public const int KeyMaxLength = 30;
    public const int NameMaxLength = 200;
    public const int LocaleMaxLength = 35;
    public const int TimeZoneMaxLength = TimeZones.MaxLength;
    public const int CurrencyLength = 3;
    public const string DefaultReferenceCurrency = "USD";

    // For EF Core.
    private Tenant()
    {
    }

    /// <summary>Keycloak organization id; never generated here.</summary>
    public Guid Id { get; private set; }

    /// <summary>Immutable key, see <see cref="TenantInfo.IsValidKey"/>.</summary>
    public string Key { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public TenantStatus Status { get; private set; }

    public string Locale { get; private set; } = string.Empty;

    public string TimeZone { get; private set; } = string.Empty;

    public string LocalCurrency { get; private set; } = string.Empty;

    public string ReferenceCurrency { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// True for a name without control characters (PostgreSQL text cannot even hold the null character) and without
    /// markup characters: it goes to Keycloak, which puts it in pages and emails. Length and emptiness are separate
    /// rules.
    /// </summary>
    public static bool HasOnlyAllowedCharacters(string name) =>
        !name.Any(static c => char.IsControl(c) || c is '<' or '>' or '&');

    /// <summary>See <see cref="TimeZones.IsValidId"/>.</summary>
    public static bool IsValidTimeZone(string? timeZone) => TimeZones.IsValidId(timeZone);

    /// <summary>True for three capital letters, the format of ISO 4217; the catalog is not checked.</summary>
    public static bool IsValidCurrency(string? currency) =>
        currency is { Length: CurrencyLength } && currency.All(char.IsAsciiLetterUpper);

    /// <summary>Creates an active tenant.</summary>
    public static Tenant Create(
        Guid id,
        string key,
        string name,
        string locale,
        string timeZone,
        string localCurrency,
        string referenceCurrency,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("The tenant id must not be empty.", nameof(id));
        }

        if (!TenantInfo.IsValidKey(key))
        {
            throw new ArgumentException("The tenant key must match [a-z0-9_]{3,30}.", nameof(key));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Require(name.Length <= NameMaxLength, "The tenant name is too long.", nameof(name));
        Require(HasOnlyAllowedCharacters(name), "The tenant name has characters that are not allowed.", nameof(name));

        var tenant = new Tenant
        {
            Id = id,
            Key = key,
            Name = name,
            Status = TenantStatus.Active,
            CreatedAt = createdAt.ToUniversalTime(),
        };
        tenant.ChangeSettings(locale, timeZone, localCurrency, referenceCurrency);
        return tenant;
    }

    public void Suspend() => Status = TenantStatus.Suspended;

    public void Activate() => Status = TenantStatus.Active;

    /// <summary>Replaces all settings; nothing changes when one of them is invalid.</summary>
    public void ChangeSettings(string locale, string timeZone, string localCurrency, string referenceCurrency)
    {
        Require(Locales.IsSupported(locale), "The locale is not supported.", nameof(locale));
        Require(IsValidTimeZone(timeZone), "The time zone must be an IANA id.", nameof(timeZone));
        Require(IsValidCurrency(localCurrency), "The currency must be an ISO 4217 code.", nameof(localCurrency));
        Require(IsValidCurrency(referenceCurrency), "The currency must be an ISO 4217 code.", nameof(referenceCurrency));

        Locale = locale;
        TimeZone = timeZone;
        LocalCurrency = localCurrency;
        ReferenceCurrency = referenceCurrency;
    }

    private static void Require(bool condition, string message, string parameter)
    {
        if (!condition)
        {
            throw new ArgumentException(message, parameter);
        }
    }
}
