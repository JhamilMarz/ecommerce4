using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.GetTenant;

namespace Platform.Modules.Tenants.Tests.Features.GetTenant;

public sealed class GetTenantHandlerTests(TenantsDatabase database) : IClassFixture<TenantsDatabase>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("get_active", false, "active")]
    [InlineData("get_suspended", true, "suspended")]
    public async Task Handle_ExistingId_ReturnsEveryField(string key, bool suspended, string status)
    {
        var tenant = TenantTests.Create(key: key);
        if (suspended)
        {
            tenant.Suspend();
        }

        await using (var scope = database.CreateScope())
        {
            var db = TenantsDatabase.Context(scope);
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(Cancellation);
        }

        await using var reading = database.CreateScope();
        var db2 = TenantsDatabase.Context(reading);
        var result = await new GetTenantHandler(db2).Handle(new GetTenantQuery(tenant.Id), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            new GetTenantResponse(
                tenant.Id,
                tenant.Key,
                tenant.Name,
                status,
                tenant.Locale,
                tenant.TimeZone,
                tenant.LocalCurrency,
                tenant.ReferenceCurrency,
                tenant.CreatedAt),
            result.Value);
        Assert.Empty(db2.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Handle_UnknownId_ReturnsNotFound()
    {
        await using var scope = database.CreateScope();
        var handler = new GetTenantHandler(TenantsDatabase.Context(scope));

        var result = await handler.Handle(new GetTenantQuery(Guid.NewGuid()), Cancellation);

        Assert.True(result.IsFailure);
        Assert.Equal(TenantsErrors.NotFound, result.Error);
    }
}
