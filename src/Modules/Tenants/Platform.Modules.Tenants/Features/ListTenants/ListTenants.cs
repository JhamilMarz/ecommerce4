using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Persistence;
using Platform.Persistence;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Features.ListTenants;

/// <summary>Searches the tenants, ordered by key. It is also the query string of the request.</summary>
/// <param name="Search">Part of the key or the name, ignoring case; null or empty: all.</param>
/// <param name="Status">One of <see cref="TenantStatusNames"/>; null or empty: all.</param>
/// <param name="Page">Page number, from 1.</param>
/// <param name="PageSize">Rows per page.</param>
internal sealed record ListTenantsQuery(
    string? Search = null,
    string? Status = null,
    int Page = PageRequest.DefaultPage,
    int PageSize = PageRequest.DefaultPageSize) : IQuery<Result<Page<ListTenantsItem>>>, IPageRequest;

internal sealed record ListTenantsItem(Guid Id, string Key, string Name, string Status, DateTimeOffset CreatedAt);

internal sealed class ListTenantsValidator : AbstractValidator<ListTenantsQuery>
{
    public ListTenantsValidator()
    {
        // One code per field: the first rule that fails.
        RuleLevelCascadeMode = CascadeMode.Stop;

        // PostgreSQL text cannot hold the null character: the query would fail.
        RuleFor(query => query.Search)
            .MaximumLength(Tenant.NameMaxLength)
            .Must(search => search?.Contains('\0') != true).WithErrorCode(ValidationErrorCodes.InvalidFormat);
        RuleFor(query => query.Status)
            .Must(status => status is TenantStatusNames.Active or TenantStatusNames.Suspended)
            .WithErrorCode(ValidationErrorCodes.Invalid)
            .When(query => !string.IsNullOrEmpty(query.Status));
        this.AddPageRequestRules();
    }
}

internal sealed class ListTenantsHandler(TenantsDbContext db)
    : IQueryHandler<ListTenantsQuery, Result<Page<ListTenantsItem>>>
{
    private const string Escape = @"\";

    public async ValueTask<Result<Page<ListTenantsItem>>> Handle(
        ListTenantsQuery query,
        CancellationToken cancellationToken)
    {
        var tenants = db.Tenants.AsNoTracking();

        if (!string.IsNullOrEmpty(query.Search))
        {
            var pattern = ContainsPattern(query.Search);
            tenants = tenants.Where(tenant =>
                EF.Functions.ILike(tenant.Key, pattern, Escape) || EF.Functions.ILike(tenant.Name, pattern, Escape));
        }

        if (!string.IsNullOrEmpty(query.Status))
        {
            // Not active is suspended, as the column is read.
            var active = query.Status == TenantStatusNames.Active;
            tenants = active
                ? tenants.Where(tenant => tenant.Status == TenantStatus.Active)
                : tenants.Where(tenant => tenant.Status != TenantStatus.Active);
        }

        return await tenants
            .OrderBy(tenant => tenant.Key)
            .ToPageAsync(
                query,
                tenant => new ListTenantsItem(
                    tenant.Id,
                    tenant.Key,
                    tenant.Name,
                    tenant.Status == TenantStatus.Active ? TenantStatusNames.Active : TenantStatusNames.Suspended,
                    tenant.CreatedAt),
                cancellationToken);
    }

    // The escape character first, or it would escape the ones added for the wildcards.
    private static string ContainsPattern(string text)
    {
        var escaped = text
            .Replace(Escape, Escape + Escape, StringComparison.Ordinal)
            .Replace("%", Escape + "%", StringComparison.Ordinal)
            .Replace("_", Escape + "_", StringComparison.Ordinal);

        return $"%{escaped}%";
    }
}
