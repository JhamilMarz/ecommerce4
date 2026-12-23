using FluentValidation;
using Mediator;
using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features.UpdateUser;

/// <summary>
/// Corrects the data of one user of the tenant of the current user. The email never changes. Holds personal data:
/// never log it.
/// </summary>
/// <param name="Id">User id.</param>
/// <param name="FirstName">First name.</param>
/// <param name="LastName">Last name.</param>
/// <param name="Locale">Language.</param>
/// <param name="TimeZone">Time zone, an IANA id.</param>
internal sealed record UpdateUserCommand(
    Guid Id,
    string FirstName,
    string LastName,
    string Locale,
    string TimeZone) : ICommand<Result>;

internal sealed class UpdateUserValidator : AbstractValidator<UpdateUserCommand>
{
    public UpdateUserValidator()
    {
        // One code per field: the first rule that fails.
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.FirstName).RequiredPersonName();
        RuleFor(command => command.LastName).RequiredPersonName();
        RuleFor(command => command.Locale).RequiredLocale();
        RuleFor(command => command.TimeZone).RequiredTimeZone();
    }
}

internal sealed partial class UpdateUserHandler(
    ITenantUsers users,
    ICurrentUser currentUser,
    ILogger<UpdateUserHandler> logger) : ICommandHandler<UpdateUserCommand, Result>
{
    public async ValueTask<Result> Handle(UpdateUserCommand command, CancellationToken cancellationToken)
    {
        // The permission check of the endpoint lets only users with a tenant in.
        var tenantId = currentUser.Tenant?.Id
            ?? throw new InvalidOperationException("The current user has no tenant.");

        // A user of another tenant is not found, as an unknown id (ADR-0015).
        if (await users.FindAsync(tenantId, command.Id, cancellationToken) is not { } user)
        {
            return IdentityErrors.UserNotFound;
        }

        var profile = new TenantUserProfile(command.FirstName, command.LastName, command.Locale, command.TimeZone);
        await users.UpdateAsync(user.Id, profile, cancellationToken);
        LogUpdated(logger, user.Id, tenantId);

        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} updated in tenant {TenantId}")]
    private static partial void LogUpdated(ILogger logger, Guid userId, Guid tenantId);
}
