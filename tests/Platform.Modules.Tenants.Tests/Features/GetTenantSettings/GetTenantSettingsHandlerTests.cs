using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.GetTenantSettings;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Tests.Features.GetTenantSettings;

public sealed class GetTenantSettingsHandlerTests(TenantsDatabase database) : IClassFixture<TenantsDatabase>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Handle_TenantOfTheUser_ReturnsItsSettings()
    {
        var own = TenantTests.Create(id: Guid.NewGuid(), key: "settings_own");
        var other = TenantTests.Create(id: Guid.NewGuid(), key: "settings_other");
        other.ChangeSettings("en", "America/Sao_Paulo", "BRL", "EUR");
        await using (var scope = database.CreateScope())
        {
            var db = TenantsDatabase.Context(scope);
            db.Tenants.AddRange(own, other);
            await db.SaveChangesAsync(Cancellation);
        }

        var result = await HandleAsync(own.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            new GetTenantSettingsResponse(own.Locale, own.TimeZone, own.LocalCurrency, own.ReferenceCurrency),
            result.Value);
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

    private async Task<Result<GetTenantSettingsResponse>> HandleAsync(Guid? tenantId)
    {
        await using var scope = database.CreateScope();
        var handler = new GetTenantSettingsHandler(TenantsDatabase.Context(scope), new StubCurrentUser(tenantId));

        return await handler.Handle(new GetTenantSettingsQuery(), Cancellation);
    }
}
