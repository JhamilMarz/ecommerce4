using Mediator;
using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features.DisableUser;

/// <summary>Takes away the access of one user of the tenant of the current user.</summary>
/// <param name="Id">User id.</param>
internal sealed record DisableUserCommand(Guid Id) : ICommand<Result>;

internal sealed partial class DisableUserHandler(
    ITenantUsers users,
    ICurrentUser currentUser,
    ILogger<DisableUserHandler> logger) : ICommandHandler<DisableUserCommand, Result>
{
    public async ValueTask<Result> Handle(DisableUserCommand command, CancellationToken cancellationToken)
    {
        // The permission check of the endpoint lets only users with a tenant in.
        var tenantId = currentUser.Tenant?.Id
            ?? throw new InvalidOperationException("The current user has no tenant.");

        if (command.Id == currentUser.UserId)
        {
            return IdentityErrors.CannotDisableSelf;
        }

        // A user of another tenant is not found, as an unknown id (ADR-0015).
        if (await users.FindAsync(tenantId, command.Id, cancellationToken) is not { } user)
        {
            return IdentityErrors.UserNotFound;
        }

        // From the first write on, not cancelled: an aborted request must not leave the sessions of a disabled user
        // or lose the log of the change.
        await users.SetEnabledAsync(user.Id, enabled: false, CancellationToken.None);
        if (user.Enabled)
        {
            LogDisabled(logger, user.Id, tenantId);
        }

        // Always, so a repeated request completes one that failed here. Disabled first: no new session can start.
        await users.EndSessionsAsync(user.Id, CancellationToken.None);

        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} disabled in tenant {TenantId}")]
    private static partial void LogDisabled(ILogger logger, Guid userId, Guid tenantId);
}
