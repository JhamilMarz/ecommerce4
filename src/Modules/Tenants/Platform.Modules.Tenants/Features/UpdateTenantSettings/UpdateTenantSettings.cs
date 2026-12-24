using FluentValidation;
using Mediator;
using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Persistence;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Features.UpdateTenantSettings;

/// <summary>
/// Replaces the settings of the tenant of the current user. It is also the body of the request.
/// </summary>
/// <param name="Locale">Default language.</param>
/// <param name="TimeZone">Default time zone, an IANA id.</param>
/// <param name="LocalCurrency">Currency of the prices.</param>
/// <param name="ReferenceCurrency">Currency of the exchange rates.</param>
internal sealed record UpdateTenantSettingsCommand(
    string Locale,
    string TimeZone,
    string LocalCurrency,
    string ReferenceCurrency) : ICommand<Result>;

internal sealed class UpdateTenantSettingsValidator : AbstractValidator<UpdateTenantSettingsCommand>
{
    public UpdateTenantSettingsValidator()
    {
        // One code per field: the first rule that fails.
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.Locale).RequiredLocale();
        RuleFor(command => command.TimeZone).RequiredTimeZone();
        RuleFor(command => command.LocalCurrency).RequiredCurrency();
        RuleFor(command => command.ReferenceCurrency).RequiredCurrency();
    }
}

internal sealed partial class UpdateTenantSettingsHandler(
    TenantsDbContext db,
    ICurrentUser currentUser,
    ILogger<UpdateTenantSettingsHandler> logger) : ICommandHandler<UpdateTenantSettingsCommand, Result>
{
    public async ValueTask<Result> Handle(UpdateTenantSettingsCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.Tenant?.Id is not { } tenantId)
        {
            return TenantsErrors.NotFound;
        }

        // Same row lock as a status change: a long one answers TENANT.BUSY, not a command timeout.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await db.LockTenantAsync(tenantId, cancellationToken);
        if (locked.IsFailure)
        {
            return locked.Error;
        }

        var tenant = locked.Value;
        tenant.ChangeSettings(command.Locale, command.TimeZone, command.LocalCurrency, command.ReferenceCurrency);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        LogUpdated(logger, tenant.Id);
        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId} settings updated")]
    private static partial void LogUpdated(ILogger logger, Guid tenantId);
}
