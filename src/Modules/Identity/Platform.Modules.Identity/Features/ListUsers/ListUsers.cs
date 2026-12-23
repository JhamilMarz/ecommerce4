using FluentValidation;
using Mediator;
using Platform.Auth;
using Platform.Modules.Identity.Users;
using Platform.Persistence;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Features.ListUsers;

/// <summary>
/// Searches the users of the tenant of the current user. It is also the query string of the request. The search may
/// hold personal data: never log it.
/// </summary>
/// <param name="Search">Part of the username, email or names, ignoring case; null or blank: all.</param>
/// <param name="Page">Page number, from 1.</param>
/// <param name="PageSize">Users per page.</param>
internal sealed record ListUsersQuery(
    string? Search = null,
    int Page = PageRequest.DefaultPage,
    int PageSize = PageRequest.DefaultPageSize) : IQuery<Result<ListUsersResponse>>, IPageRequest;

/// <summary>One page of users. There is no total (ADR-0015).</summary>
/// <param name="Items">Users of the page.</param>
/// <param name="Page">Page number, from 1.</param>
/// <param name="PageSize">Users per page.</param>
/// <param name="HasMore">Whether there is a next page.</param>
internal sealed record ListUsersResponse(IReadOnlyList<UserResponse> Items, int Page, int PageSize, bool HasMore);

internal sealed class ListUsersValidator : AbstractValidator<ListUsersQuery>
{
    public const int SearchMaxLength = 200;

    public ListUsersValidator()
    {
        // One code per field: the first rule that fails.
        RuleLevelCascadeMode = CascadeMode.Stop;

        // The database of the identity provider cannot hold the null character.
        RuleFor(query => query.Search)
            .MaximumLength(SearchMaxLength)
            .Must(search => search?.Contains('\0') != true).WithErrorCode(ValidationErrorCodes.InvalidFormat);
        this.AddPageRequestRules();
    }
}

internal sealed class ListUsersHandler(ITenantUsers users, ICurrentUser currentUser)
    : IQueryHandler<ListUsersQuery, Result<ListUsersResponse>>
{
    public async ValueTask<Result<ListUsersResponse>> Handle(
        ListUsersQuery query,
        CancellationToken cancellationToken)
    {
        // The permission check of the endpoint lets only users with a tenant in.
        var tenantId = currentUser.Tenant?.Id
            ?? throw new InvalidOperationException("The current user has no tenant.");

        var list = await users.ListAsync(tenantId, query.Search, query.Page, query.PageSize, cancellationToken);

        return new ListUsersResponse(
            [.. list.Items.Select(UserResponse.From)],
            query.Page,
            query.PageSize,
            list.HasMore);
    }
}
