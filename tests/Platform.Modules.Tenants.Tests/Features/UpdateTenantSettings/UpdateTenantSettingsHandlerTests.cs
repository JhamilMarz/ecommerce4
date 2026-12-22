using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.UpdateTenantSettings;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Tests.Features.UpdateTenantSettings;

public sealed class UpdateTenantSettingsHandlerTests(TenantsDatabase database) : IClassFixture<TenantsDatabase>
{
    private static readonly UpdateTenantSettingsCommand _command = new("en", "America/Sao_Paulo", "BRL", "EUR");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Handle_TenantOfTheUser_ChangesOnlyItsSettings()
    {
        var own = TenantTests.Create(id: Guid.NewGuid(), key: "update_own");
        var other = TenantTests.Create(id: Guid.NewGuid(), key: "update_other");
        await using (var scope = database.CreateScope())
        {
            var db = TenantsDatabase.Context(scope);
            db.Tenants.AddRange(own, other);
            await db.SaveChangesAsync(Cancellation);
        }

        var result = await HandleAsync(own.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(("en", "America/Sao_Paulo", "BRL", "EUR"), await StoredAsync(own.Id));
        Assert.Equal(
            (other.Locale, other.TimeZone, other.LocalCurrency, other.ReferenceCurrency),
            await StoredAsync(other.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_NoStoredTenant_ReturnsNotFound(bool hasTenant)
    {
        var result = await HandleAsync(hasTenant ? Guid.NewGuid() : null);

        Assert.True(result.IsFailure);
        Assert.Equal(TenantsErrors.NotFound, result.Error);
    }

    private async Task<Result> HandleAsync(Guid? tenantId)
    {
        await using var scope = database.CreateScope();
        var handler = new UpdateTenantSettingsHandler(
            TenantsDatabase.Context(scope),
            new StubCurrentUser(tenantId),
            NullLogger<UpdateTenantSettingsHandler>.Instance);

        return await handler.Handle(_command, Cancellation);
    }

    private async Task<(string, string, string, string)> StoredAsync(Guid id)
    {
        await using var scope = database.CreateScope();
        var tenant = await TenantsDatabase.Context(scope).Tenants
            .AsNoTracking()
            .SingleAsync(tenant => tenant.Id == id, Cancellation);

        return (tenant.Locale, tenant.TimeZone, tenant.LocalCurrency, tenant.ReferenceCurrency);
    }
}
