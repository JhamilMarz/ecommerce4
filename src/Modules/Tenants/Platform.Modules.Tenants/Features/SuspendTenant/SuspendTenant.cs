using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Organizations;
using Platform.Modules.Tenants.Persistence;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Features.SuspendTenant;

/// <summary>Suspends a tenant: its users lose access when their access token expires (ADR-0003).</summary>
/// <param name="Id">Tenant id.</param>
internal sealed record SuspendTenantCommand(Guid Id) : ICommand<Result>;

internal sealed partial class SuspendTenantHandler(
    TenantsDbContext db,
    ITenantOrganizations organizations,
    ILogger<SuspendTenantHandler> logger) : ICommandHandler<SuspendTenantCommand, Result>
{
    public async ValueTask<Result> Handle(SuspendTenantCommand command, CancellationToken cancellationToken)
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
        await organizations.SetEnabledAsync(tenant.Id, false, cancellationToken);

        if (tenant.Status == TenantStatus.Suspended)
        {
            return Result.Success();
        }

        tenant.Suspend();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        LogSuspended(logger, tenant.Id);
        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId} suspended")]
    private static partial void LogSuspended(ILogger logger, Guid tenantId);
}
