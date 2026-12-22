using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Organizations;
using Platform.Modules.Tenants.Persistence;
using Platform.MultiTenancy;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Features.CreateTenant;

/// <summary>Creates an active tenant and its organization. It is also the body of the request.</summary>
/// <param name="Key">Immutable key, see <see cref="TenantInfo.IsValidKey"/>.</param>
/// <param name="Name">Display name.</param>
/// <param name="Locale">Default language.</param>
/// <param name="TimeZone">Default time zone, an IANA id.</param>
/// <param name="LocalCurrency">Currency of the prices.</param>
/// <param name="ReferenceCurrency">Null: <see cref="Tenant.DefaultReferenceCurrency"/>.</param>
internal sealed record CreateTenantCommand(
    string Key,
    string Name,
    string Locale,
    string TimeZone,
    string LocalCurrency,
    string? ReferenceCurrency = null) : ICommand<Result<CreateTenantResponse>>;

internal sealed record CreateTenantResponse(Guid Id, string Key);

internal sealed class CreateTenantValidator : AbstractValidator<CreateTenantCommand>
{
    public CreateTenantValidator()
    {
        // One code per field: the first rule that fails.
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.Key)
            .NotEmpty()
            .Must(TenantInfo.IsValidKey).WithErrorCode(ValidationErrorCodes.InvalidFormat);
        RuleFor(command => command.Name)
            .NotEmpty()
            .MaximumLength(Tenant.NameMaxLength);
        RuleFor(command => command.Locale)
            .NotEmpty()
            .Must(Tenant.IsSupportedLocale).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleFor(command => command.TimeZone)
            .NotEmpty()
            .Must(Tenant.IsValidTimeZone).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleFor(command => command.LocalCurrency)
            .NotEmpty()
            .Must(Tenant.IsValidCurrency).WithErrorCode(ValidationErrorCodes.InvalidFormat);
        RuleFor(command => command.ReferenceCurrency)
            .Must(Tenant.IsValidCurrency).WithErrorCode(ValidationErrorCodes.InvalidFormat)
            .When(command => command.ReferenceCurrency is not null);
    }
}

internal sealed partial class CreateTenantHandler(
    TenantsDbContext db,
    ITenantOrganizations organizations,
    TimeProvider timeProvider,
    ILogger<CreateTenantHandler> logger) : ICommandHandler<CreateTenantCommand, Result<CreateTenantResponse>>
{
    public async ValueTask<Result<CreateTenantResponse>> Handle(
        CreateTenantCommand command,
        CancellationToken cancellationToken)
    {
        if (await db.Tenants.AnyAsync(tenant => tenant.Key == command.Key, cancellationToken))
        {
            return TenantsErrors.KeyTaken;
        }

        // If the insert fails, the organization stays and the next attempt with this key adopts it (ADR-0003).
        var id = await organizations.EnsureAsync(command.Key, command.Name, cancellationToken);

        db.Tenants.Add(Tenant.Create(
            id,
            command.Key,
            command.Name,
            command.Locale,
            command.TimeZone,
            command.LocalCurrency,
            command.ReferenceCurrency ?? Tenant.DefaultReferenceCurrency,
            timeProvider.GetUtcNow()));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsKeyTaken(exception))
        {
            // A parallel request with the same key passed the first check too and won.
            return TenantsErrors.KeyTaken;
        }

        LogCreated(logger, id);
        return new CreateTenantResponse(id, command.Key);
    }

    // The primary key too: both requests get the id of the same organization.
    private static bool IsKeyTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: TenantConfiguration.PrimaryKeyName or TenantConfiguration.KeyIndexName,
        };

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId} created")]
    private static partial void LogCreated(ILogger logger, Guid tenantId);
}
