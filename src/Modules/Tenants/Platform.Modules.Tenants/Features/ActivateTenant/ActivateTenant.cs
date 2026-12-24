using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Organizations;
using Platform.Modules.Tenants.Persistence;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Features.ActivateTenant;

/// <summary>Activates a suspended tenant: its users can sign in again.</summary>
/// <param name="Id">Tenant id.</param>
internal sealed record ActivateTenantCommand(Guid Id) : ICommand<Result>;

internal sealed partial class ActivateTenantHandler(
    TenantsDbContext db,
    ITenantOrganizations organizations,
    ILogger<ActivateTenantHandler> logger) : ICommandHandler<ActivateTenantCommand, Result>
{
    public async ValueTask<Result> Handle(ActivateTenantCommand command, CancellationToken cancellationToken)
    {
        // One status change per tenant at a time: else Keycloak and the stored status can diverge.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await db.LockTenantAsync(command.Id, cancellationToken);
        if (locked.IsFailure)
        {
            return locked.Error;
        }

        var tenant = locked.Value;

        // Keycloak first, and even when the status is already set: repeating the request repairs a partial failure.
        await organizations.SetEnabledAsync(tenant.Id, true, cancellationToken);

        if (tenant.Status == TenantStatus.Active)
        {
            return Result.Success();
        }

        tenant.Activate();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        LogActivated(logger, tenant.Id);
        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId} activated")]
    private static partial void LogActivated(ILogger logger, Guid tenantId);
}
