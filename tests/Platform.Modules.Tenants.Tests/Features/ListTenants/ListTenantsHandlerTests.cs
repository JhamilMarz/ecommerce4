using Microsoft.EntityFrameworkCore;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.ListTenants;
using Platform.Persistence;

namespace Platform.Modules.Tenants.Tests.Features.ListTenants;

/// <summary>Lists see every row, so each test replaces the content of the table.</summary>
public sealed class ListTenantsHandlerTests(TenantsDatabase database)
    : IClassFixture<TenantsDatabase>, IAsyncLifetime
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var scope = database.CreateScope();
        var db = TenantsDatabase.Context(scope);
        await db.Tenants.ExecuteDeleteAsync(Cancellation);

        var suspended = Tenant("delta", "Under_score Ltd");
        suspended.Suspend();
        db.Tenants.AddRange(
            Tenant("charlie", "100% Health"),
            Tenant("alpha", @"Back\Slash"),
            suspended,
            Tenant("bra_vo", "Clinic One"));
        await db.SaveChangesAsync(Cancellation);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Handle_NoFilter_ReturnsAllOrderedByKey()
    {
        var page = await ListAsync(new ListTenantsQuery());

        Assert.Equal(["alpha", "bra_vo", "charlie", "delta"], page.Items.Select(item => item.Key));
        Assert.Equal((1, 20, 4), (page.Number, page.PageSize, page.Total));
        Assert.Equal(["active", "active", "active", "suspended"], page.Items.Select(item => item.Status));
    }

    [Fact]
    public async Task Handle_SecondPage_ReturnsItsRowsAndTheTotal()
    {
        var page = await ListAsync(new ListTenantsQuery(Page: 2, PageSize: 3));

        Assert.Equal(["delta"], page.Items.Select(item => item.Key));
        Assert.Equal((2, 3, 4), (page.Number, page.PageSize, page.Total));
    }

    [Theory]
    [InlineData("LPH", null, "alpha")]
    [InlineData("clinic", null, "bra_vo")]
    [InlineData("_", null, "bra_vo,delta")]
    [InlineData("%", null, "charlie")]
    [InlineData(@"\", null, "alpha")]
    [InlineData("nothing", null, "")]
    [InlineData("", "", "alpha,bra_vo,charlie,delta")]
    [InlineData(null, "active", "alpha,bra_vo,charlie")]
    [InlineData(null, "suspended", "delta")]
    [InlineData("_", "active", "bra_vo")]
    [InlineData("_", "suspended", "delta")]
    public async Task Handle_Filters_ReturnTheMatchingTenants(string? search, string? status, string keys)
    {
        var page = await ListAsync(new ListTenantsQuery(search, status));

        Assert.Equal(
            keys.Split(',', StringSplitOptions.RemoveEmptyEntries),
            page.Items.Select(item => item.Key));
        Assert.Equal(page.Items.Count, page.Total);
    }

    private static Tenant Tenant(string key, string name) =>
        Domain.Tenant.Create(
            Guid.NewGuid(), key, name, "es", "America/La_Paz", "BOB", "USD", DateTimeOffset.UnixEpoch);

    private async Task<Page<ListTenantsItem>> ListAsync(ListTenantsQuery query)
    {
        await using var scope = database.CreateScope();
        var db = TenantsDatabase.Context(scope);

        var result = await new ListTenantsHandler(db).Handle(query, Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Empty(db.ChangeTracker.Entries());
        return result.Value;
    }
}
