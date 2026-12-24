using Mediator;
using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features.EnableUser;

/// <summary>Gives back the access of one user of the tenant of the current user.</summary>
/// <param name="Id">User id.</param>
internal sealed record EnableUserCommand(Guid Id) : ICommand<Result>;

internal sealed partial class EnableUserHandler(
    ITenantUsers users,
    ICurrentUser currentUser,
    ILogger<EnableUserHandler> logger) : ICommandHandler<EnableUserCommand, Result>
{
    public async ValueTask<Result> Handle(EnableUserCommand command, CancellationToken cancellationToken)
    {
        // The permission check of the endpoint lets only users with a tenant in.
        var tenantId = currentUser.Tenant?.Id
            ?? throw new InvalidOperationException("The current user has no tenant.");

        // The token of a disabled user works until it expires: it must not undo the disable.
        if (command.Id == currentUser.UserId)
        {
            return IdentityErrors.CannotEnableSelf;
        }

        // A user of another tenant is not found, as an unknown id (ADR-0015).
        if (await users.FindAsync(tenantId, command.Id, cancellationToken) is not { } user)
        {
            return IdentityErrors.UserNotFound;
        }

        // From the first write on, not cancelled: an aborted request must not lose the log of the change.
        // A disable that failed half way left the sessions: their refresh tokens would work again.
        if (!user.Enabled)
        {
            await users.EndSessionsAsync(user.Id, CancellationToken.None);
        }

        await users.SetEnabledAsync(user.Id, enabled: true, CancellationToken.None);
        if (!user.Enabled)
        {
            LogEnabled(logger, user.Id, tenantId);
        }

        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} enabled in tenant {TenantId}")]
    private static partial void LogEnabled(ILogger logger, Guid userId, Guid tenantId);
}
