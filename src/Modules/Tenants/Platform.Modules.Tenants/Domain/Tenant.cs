using Platform.MultiTenancy;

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
    public const int TimeZoneMaxLength = 64;
    public const int CurrencyLength = 3;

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

        RequireText(name, NameMaxLength, nameof(name));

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
        RequireText(locale, LocaleMaxLength, nameof(locale));
        RequireText(timeZone, TimeZoneMaxLength, nameof(timeZone));
        RequireCurrency(localCurrency, nameof(localCurrency));
        RequireCurrency(referenceCurrency, nameof(referenceCurrency));

        Locale = locale;
        TimeZone = timeZone;
        LocalCurrency = localCurrency;
        ReferenceCurrency = referenceCurrency;
    }

    private static void RequireText(string value, int maxLength, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        if (value.Length > maxLength)
        {
            throw new ArgumentException($"The value must have at most {maxLength} characters.", parameter);
        }
    }

    private static void RequireCurrency(string value, string parameter)
    {
        ArgumentNullException.ThrowIfNull(value, parameter);
        if (value.Length != CurrencyLength || !value.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("The currency must be an ISO 4217 code.", parameter);
        }
    }
}
