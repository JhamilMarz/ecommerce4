using Mediator;
using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features.ResendInvitation;

/// <summary>Emails the invitation again to a pending user of the tenant of the current user.</summary>
/// <param name="Id">User id.</param>
internal sealed record ResendInvitationCommand(Guid Id) : ICommand<Result>;

internal sealed partial class ResendInvitationHandler(
    ITenantUsers users,
    ICurrentUser currentUser,
    ILogger<ResendInvitationHandler> logger) : ICommandHandler<ResendInvitationCommand, Result>
{
    public async ValueTask<Result> Handle(ResendInvitationCommand command, CancellationToken cancellationToken)
    {
        // The permission check of the endpoint lets only users with a tenant in.
        var tenantId = currentUser.Tenant?.Id
            ?? throw new InvalidOperationException("The current user has no tenant.");

        // A user of another tenant is not found, as an unknown id (ADR-0015).
        if (await users.FindAsync(tenantId, command.Id, cancellationToken) is not { } user)
        {
            return IdentityErrors.UserNotFound;
        }

        // Checked first: enabling a user who accepted does not make a new invitation possible.
        if (!user.Pending)
        {
            return IdentityErrors.InvitationAccepted;
        }

        // Keycloak refuses to email a disabled user.
        if (!user.Enabled)
        {
            return IdentityErrors.UserDisabled;
        }

        // The email is the whole request, so its failure is not caught.
        await users.SendInvitationAsync(user.Id, cancellationToken);
        LogResent(logger, user.Id, tenantId);

        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Invitation of user {UserId} sent again in tenant {TenantId}")]
    private static partial void LogResent(ILogger logger, Guid userId, Guid tenantId);
}
