using Platform.Modules.Identity.Features;
using Platform.Modules.Identity.Features.ListUsers;

namespace Platform.Modules.Identity.Tests.Features.ListUsers;

public sealed class ListUsersHandlerTests
{
    private static readonly Guid _tenantId = Guid.NewGuid();

    private readonly StubTenantDirectory _users = new();

    [Fact]
    public async Task Handle_Page_ReturnsTheUsersOfTheTenantOfTheCaller()
    {
        var user = StubTenantDirectory.CreateUser();
        _users.List = new([user], HasMore: true);
        var handler = new ListUsersHandler(_users, new StubCurrentUser(_tenantId));

        var result = await handler.Handle(new ListUsersQuery("ana", 2, 1), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal([UserResponse.From(user)], result.Value.Items);
        Assert.Equal((2, 1, true), (result.Value.Page, result.Value.PageSize, result.Value.HasMore));
        Assert.Equal((_tenantId, "ana", 2, 1), Assert.Single(_users.Lists));
    }

    [Fact]
    public async Task Handle_CallerWithoutTenant_ThrowsWithoutACall()
    {
        var handler = new ListUsersHandler(_users, new StubCurrentUser(null));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(new ListUsersQuery(), TestContext.Current.CancellationToken).AsTask());

        Assert.Empty(_users.Lists);
    }
}
