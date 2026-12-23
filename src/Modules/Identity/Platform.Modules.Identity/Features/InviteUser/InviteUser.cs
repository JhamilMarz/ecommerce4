using FluentValidation;
using Mediator;
using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features.InviteUser;

/// <summary>
/// Adds a user to the tenant of the current user and emails a link to set a credential. It is also the body of the
/// request. Holds personal data: never log it.
/// </summary>
/// <param name="Email">Email, also the username.</param>
/// <param name="FirstName">First name.</param>
/// <param name="LastName">Last name.</param>
/// <param name="Locale">Language, also of the email.</param>
/// <param name="TimeZone">Time zone, an IANA id.</param>
internal sealed record InviteUserCommand(
    string Email,
    string FirstName,
    string LastName,
    string Locale,
    string TimeZone) : ICommand<Result<InviteUserResponse>>, IInvitedUser;

internal sealed class InviteUserValidator : AbstractValidator<InviteUserCommand>
{
    public InviteUserValidator() => Include(new InvitedUserValidator());
}

internal sealed class InviteUserHandler(
    ITenantUsers users,
    ICurrentUser currentUser,
    ILogger<InviteUserHandler> logger) : ICommandHandler<InviteUserCommand, Result<InviteUserResponse>>
{
    public async ValueTask<Result<InviteUserResponse>> Handle(
        InviteUserCommand command,
        CancellationToken cancellationToken)
    {
        // The permission check of the endpoint lets only users with a tenant in.
        var tenantId = currentUser.Tenant?.Id
            ?? throw new InvalidOperationException("The current user has no tenant.");

        return await UserInvitation.InviteAsync(users, logger, tenantId, command, cancellationToken);
    }
}
