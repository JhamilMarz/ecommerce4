using FluentValidation;
using Mediator;
using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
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
    string TimeZone) : ICommand<Result<InviteUserResponse>>;

/// <param name="Id">User id.</param>
/// <param name="InvitationSent">False: the user exists, but the email could not be sent.</param>
internal sealed record InviteUserResponse(Guid Id, bool InvitationSent);

internal sealed class InviteUserValidator : AbstractValidator<InviteUserCommand>
{
    public InviteUserValidator()
    {
        // One code per field: the first rule that fails.
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.Email).RequiredEmail();
        RuleFor(command => command.FirstName).RequiredPersonName();
        RuleFor(command => command.LastName).RequiredPersonName();
        RuleFor(command => command.Locale).RequiredLocale();
        RuleFor(command => command.TimeZone).RequiredTimeZone();
    }
}

internal sealed partial class InviteUserHandler(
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

        var user = new NewTenantUser(
            command.Email,
            command.FirstName,
            command.LastName,
            command.Locale,
            command.TimeZone);
        if (await users.AddAsync(tenantId, user, cancellationToken) is not { } id)
        {
            return IdentityErrors.EmailTaken;
        }

        LogInvited(logger, id, tenantId);
        return new InviteUserResponse(id, await TrySendInvitationAsync(id, cancellationToken));
    }

    // The user already exists, so a failed email is not a failed request.
    private async Task<bool> TrySendInvitationAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await users.SendInvitationAsync(id, cancellationToken);
            return true;
        }
        catch (HttpRequestException exception)
        {
            LogNotSent(logger, id, (int?)exception.StatusCode);
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Timeout of the provider.
            LogNotSent(logger, id, null);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} invited to tenant {TenantId}")]
    private static partial void LogInvited(ILogger logger, Guid userId, Guid tenantId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Invitation email of user {UserId} not sent, identity provider status {StatusCode}")]
    private static partial void LogNotSent(ILogger logger, Guid userId, int? statusCode);
}
