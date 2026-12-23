using FluentValidation;
using Platform.Modules.Tenants.Domain;
using Platform.SharedKernel;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Features;

/// <summary>
/// The rules of the tenant settings, shared by the features that receive them. The validator stops at the first
/// failing rule of a field (<see cref="CascadeMode.Stop"/>).
/// </summary>
internal static class TenantSettingsRules
{
    public static IRuleBuilderOptions<T, string> RequiredLocale<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .Must(Locales.IsSupported).WithErrorCode(ValidationErrorCodes.Invalid);

    public static IRuleBuilderOptions<T, string> RequiredTimeZone<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .Must(TimeZones.IsValidId).WithErrorCode(ValidationErrorCodes.Invalid);

    public static IRuleBuilderOptions<T, string> RequiredCurrency<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().CurrencyFormat();

    /// <summary>For an optional currency: the caller decides when the rule applies.</summary>
    public static IRuleBuilderOptions<T, TProperty> CurrencyFormat<T, TProperty>(
        this IRuleBuilder<T, TProperty> rule)
        where TProperty : class? =>
        rule.Must(value => Tenant.IsValidCurrency(value as string))
            .WithErrorCode(ValidationErrorCodes.InvalidFormat);
}
