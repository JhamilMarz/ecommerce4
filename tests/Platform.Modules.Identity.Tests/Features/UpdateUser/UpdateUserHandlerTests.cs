using Microsoft.Extensions.Logging;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Features.UpdateUser;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Tests.Features.UpdateUser;

public sealed class UpdateUserHandlerTests
{
    private static readonly Guid _tenantId = Guid.NewGuid();

    private readonly StubTenantDirectory _users = new();
    private readonly RecordingLogger<UpdateUserHandler> _logger = new();

    [Fact]
    public async Task Handle_UserOfTheTenant_UpdatesAndLogsIdsOnly()
    {
        var user = StubTenantDirectory.CreateUser();
        _users.User = user;

        var result = await HandleAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal((_tenantId, user.Id), Assert.Single(_users.Finds));
        Assert.Equal(
            (user.Id, new TenantUserProfile("Zoraida", "Quisbert", "en", "Europe/Madrid")),
            Assert.Single(_users.Updates));
        Assert.Equal(
            [(LogLevel.Information, $"User {user.Id} updated in tenant {_tenantId}")],
            _logger.Entries);
    }

    [Fact]
    public async Task Handle_NoUserInTheTenant_ReturnsNotFoundWithoutAChange()
    {
        var result = await HandleAsync(Guid.NewGuid());

        Assert.Equal(IdentityErrors.UserNotFound, result.Error);
        Assert.Empty(_users.Updates);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_CallerWithoutTenant_ThrowsWithoutACall()
    {
        var handler = new UpdateUserHandler(_users, new StubCurrentUser(null), _logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(Command(Guid.NewGuid()), TestContext.Current.CancellationToken).AsTask());

        Assert.Empty(_users.Finds);
    }

    private static UpdateUserCommand Command(Guid id) => new(id, "Zoraida", "Quisbert", "en", "Europe/Madrid");

    private Task<Result> HandleAsync(Guid id) =>
        new UpdateUserHandler(_users, new StubCurrentUser(_tenantId), _logger)
            .Handle(Command(id), TestContext.Current.CancellationToken)
            .AsTask();
}
