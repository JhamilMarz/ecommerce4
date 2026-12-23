using FluentValidation;
using Microsoft.Extensions.Logging;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features;

/// <summary>Data of a user to invite, in every request that invites one. Holds personal data: never log it.</summary>
internal interface IInvitedUser
{
    string Email { get; }

    string FirstName { get; }

    string LastName { get; }

    string Locale { get; }

    string TimeZone { get; }
}

/// <param name="Id">User id.</param>
/// <param name="InvitationSent">False: the user exists, but the email could not be sent.</param>
internal sealed record InviteUserResponse(Guid Id, bool InvitationSent);

internal sealed class InvitedUserValidator : AbstractValidator<IInvitedUser>
{
    public InvitedUserValidator()
    {
        // One code per field: the first rule that fails.
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(user => user.Email).RequiredEmail();
        RuleFor(user => user.FirstName).RequiredPersonName();
        RuleFor(user => user.LastName).RequiredPersonName();
        RuleFor(user => user.Locale).RequiredLocale();
        RuleFor(user => user.TimeZone).RequiredTimeZone();
    }
}

/// <summary>Invites a user to a tenant. The caller has decided which tenant and that it may.</summary>
internal static partial class UserInvitation
{
    public static async Task<Result<InviteUserResponse>> InviteAsync(
        ITenantUsers users,
        ILogger logger,
        Guid tenantId,
        IInvitedUser invited,
        CancellationToken cancellationToken)
    {
        var user = new NewTenantUser(
            invited.Email,
            invited.FirstName,
            invited.LastName,
            invited.Locale,
            invited.TimeZone);
        if (await users.AddAsync(tenantId, user, cancellationToken) is not { } id)
        {
            return IdentityErrors.EmailTaken;
        }

        LogInvited(logger, id, tenantId);
        return new InviteUserResponse(id, await TrySendInvitationAsync(users, logger, id, cancellationToken));
    }

    // The user already exists, so a failed email is not a failed request.
    private static async Task<bool> TrySendInvitationAsync(
        ITenantUsers users,
        ILogger logger,
        Guid id,
        CancellationToken cancellationToken)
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
