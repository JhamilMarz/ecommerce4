using Mediator;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Persistence;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Features.GetTenant;

/// <summary>Reads one tenant.</summary>
/// <param name="Id">Tenant id.</param>
internal sealed record GetTenantQuery(Guid Id) : IQuery<Result<GetTenantResponse>>;

internal sealed record GetTenantResponse(
    Guid Id,
    string Key,
    string Name,
    string Status,
    string Locale,
    string TimeZone,
    string LocalCurrency,
    string ReferenceCurrency,
    DateTimeOffset CreatedAt);

internal sealed class GetTenantHandler(TenantsDbContext db)
    : IQueryHandler<GetTenantQuery, Result<GetTenantResponse>>
{
    public async ValueTask<Result<GetTenantResponse>> Handle(
        GetTenantQuery query,
        CancellationToken cancellationToken)
    {
        var response = await db.Tenants
            .AsNoTracking()
            .Where(tenant => tenant.Id == query.Id)
            .Select(tenant => new GetTenantResponse(
                tenant.Id,
                tenant.Key,
                tenant.Name,
                tenant.Status == TenantStatus.Active ? TenantStatusNames.Active : TenantStatusNames.Suspended,
                tenant.Locale,
                tenant.TimeZone,
                tenant.LocalCurrency,
                tenant.ReferenceCurrency,
                tenant.CreatedAt))
            .SingleOrDefaultAsync(cancellationToken);

        return response is null ? TenantsErrors.NotFound : response;
    }
}
