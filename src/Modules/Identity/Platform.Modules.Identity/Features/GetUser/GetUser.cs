using Mediator;
using Platform.Auth;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features.GetUser;

/// <summary>Reads one user of the tenant of the current user.</summary>
/// <param name="Id">User id.</param>
internal sealed record GetUserQuery(Guid Id) : IQuery<Result<UserResponse>>;

internal sealed class GetUserHandler(ITenantUsers users, ICurrentUser currentUser)
    : IQueryHandler<GetUserQuery, Result<UserResponse>>
{
    public async ValueTask<Result<UserResponse>> Handle(GetUserQuery query, CancellationToken cancellationToken)
    {
        // The permission check of the endpoint lets only users with a tenant in.
        var tenantId = currentUser.Tenant?.Id
            ?? throw new InvalidOperationException("The current user has no tenant.");

        // A user of another tenant is not found, as an unknown id (ADR-0015).
        if (await users.FindAsync(tenantId, query.Id, cancellationToken) is not { } user)
        {
            return IdentityErrors.UserNotFound;
        }

        return UserResponse.From(user);
    }
}
