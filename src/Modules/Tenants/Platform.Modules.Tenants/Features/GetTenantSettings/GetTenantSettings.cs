using Mediator;
using Microsoft.EntityFrameworkCore;
using Platform.Auth;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Persistence;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Features.GetTenantSettings;

/// <summary>Reads the settings of the tenant of the current user.</summary>
internal sealed record GetTenantSettingsQuery : IQuery<Result<GetTenantSettingsResponse>>;

internal sealed record GetTenantSettingsResponse(
    string Locale,
    string TimeZone,
    string LocalCurrency,
    string ReferenceCurrency);

internal sealed class GetTenantSettingsHandler(TenantsDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetTenantSettingsQuery, Result<GetTenantSettingsResponse>>
{
    public async ValueTask<Result<GetTenantSettingsResponse>> Handle(
        GetTenantSettingsQuery query,
        CancellationToken cancellationToken)
    {
        if (currentUser.Tenant?.Id is not { } tenantId)
        {
            return TenantsErrors.NotFound;
        }

        var response = await db.Tenants
            .AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => new GetTenantSettingsResponse(
                tenant.Locale,
                tenant.TimeZone,
                tenant.LocalCurrency,
                tenant.ReferenceCurrency))
            .SingleOrDefaultAsync(cancellationToken);

        return response is null ? TenantsErrors.NotFound : response;
    }
}
