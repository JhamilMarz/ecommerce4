using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Features;
using Platform.Modules.Identity.Features.GetUser;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Tests.Features.GetUser;

public sealed class GetUserHandlerTests
{
    private static readonly Guid _tenantId = Guid.NewGuid();

    private readonly StubTenantDirectory _users = new();

    [Fact]
    public async Task Handle_UserOfTheTenant_ReturnsEveryField()
    {
        var user = StubTenantDirectory.CreateUser();
        _users.User = user;

        var result = await HandleAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            new UserResponse(
                user.Id,
                "ana@acme.test",
                "Ana",
                "Rojas",
                "es",
                "America/La_Paz",
                Enabled: true,
                Pending: false,
                DateTimeOffset.UnixEpoch),
            result.Value);
        Assert.Equal((_tenantId, user.Id), Assert.Single(_users.Finds));
    }

    [Fact]
    public async Task Handle_NoUserInTheTenant_ReturnsNotFound()
    {
        var result = await HandleAsync(Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(IdentityErrors.UserNotFound, result.Error);
    }

    [Fact]
    public async Task Handle_CallerWithoutTenant_ThrowsWithoutACall()
    {
        var handler = new GetUserHandler(_users, new StubCurrentUser(null));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(new GetUserQuery(Guid.NewGuid()), TestContext.Current.CancellationToken).AsTask());

        Assert.Empty(_users.Finds);
    }

    private Task<Result<UserResponse>> HandleAsync(Guid id) =>
        new GetUserHandler(_users, new StubCurrentUser(_tenantId))
            .Handle(new GetUserQuery(id), TestContext.Current.CancellationToken)
            .AsTask();
}
