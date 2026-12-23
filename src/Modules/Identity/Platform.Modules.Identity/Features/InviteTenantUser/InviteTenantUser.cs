using FluentValidation;
using Mediator;
using Microsoft.Extensions.Logging;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features.InviteTenantUser;

/// <summary>
/// <c>InviteUser</c> for the platform admin, who names the tenant: a new tenant has no user who could invite.
/// Holds personal data: never log it.
/// </summary>
/// <param name="TenantId">Tenant of the route, also the organization id.</param>
/// <param name="Email">Email, also the username.</param>
/// <param name="FirstName">First name.</param>
/// <param name="LastName">Last name.</param>
/// <param name="Locale">Language, also of the email.</param>
/// <param name="TimeZone">Time zone, an IANA id.</param>
internal sealed record InviteTenantUserCommand(
    Guid TenantId,
    string Email,
    string FirstName,
    string LastName,
    string Locale,
    string TimeZone) : ICommand<Result<InviteUserResponse>>, IInvitedUser;

internal sealed class InviteTenantUserValidator : AbstractValidator<InviteTenantUserCommand>
{
    public InviteTenantUserValidator() => Include(new InvitedUserValidator());
}

internal sealed class InviteTenantUserHandler(ITenantUsers users, ILogger<InviteTenantUserHandler> logger)
    : ICommandHandler<InviteTenantUserCommand, Result<InviteUserResponse>>
{
    public async ValueTask<Result<InviteUserResponse>> Handle(
        InviteTenantUserCommand command,
        CancellationToken cancellationToken)
    {
        // Before the user is created: a failed join would leave it without a tenant.
        return await users.IsTenantActiveAsync(command.TenantId, cancellationToken) switch
        {
            null => IdentityErrors.TenantNotFound,
            false => IdentityErrors.TenantSuspended,
            true => await UserInvitation.InviteAsync(users, logger, command.TenantId, command, cancellationToken),
        };
    }
}
