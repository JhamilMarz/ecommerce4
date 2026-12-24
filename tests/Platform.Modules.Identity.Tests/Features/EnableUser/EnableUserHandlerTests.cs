using Microsoft.Extensions.Logging;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Features.EnableUser;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Tests.Features.EnableUser;

public sealed class EnableUserHandlerTests
{
    private static readonly Guid _tenantId = Guid.NewGuid();

    private readonly StubTenantDirectory _users = new();
    private readonly RecordingLogger<EnableUserHandler> _logger = new();

    [Fact]
    public async Task Handle_DisabledUser_EndsOldSessionsThenEnablesAndLogs()
    {
        var user = StubTenantDirectory.CreateUser() with { Enabled = false };
        _users.User = user;

        var result = await HandleAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal((_tenantId, user.Id), Assert.Single(_users.Finds));
        Assert.Equal(
            [("logout", user.Id), ("enable", user.Id)],
            _users.Writes.Select(write => (write.Call, write.UserId)));
        Assert.Equal(
            [(LogLevel.Information, $"User {user.Id} enabled in tenant {_tenantId}")],
            _logger.Entries);
    }

    [Fact]
    public async Task Handle_EnabledUser_KeepsTheSessionsAndLogsNothing()
    {
        var user = StubTenantDirectory.CreateUser();
        _users.User = user;

        var result = await HandleAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal("enable", Assert.Single(_users.Writes).Call);
        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task Handle_RequestCancelled_WritesAreNotCancelled(bool enabled, int writes)
    {
        _users.User = StubTenantDirectory.CreateUser() with { Enabled = enabled };

        await new EnableUserHandler(_users, new StubCurrentUser(_tenantId), _logger)
            .Handle(new EnableUserCommand(_users.User.Id), new CancellationToken(canceled: true));

        Assert.Equal(
            Enumerable.Repeat(CancellationToken.None, writes),
            _users.Writes.Select(write => write.Cancellation));
    }

    [Fact]
    public async Task Handle_SessionsNotEnded_ThrowsAndStaysDisabled()
    {
        _users.User = StubTenantDirectory.CreateUser() with { Enabled = false };
        _users.SessionsFailure = new HttpRequestException("x");

        await Assert.ThrowsAsync<HttpRequestException>(() => HandleAsync(_users.User.Id));

        Assert.Equal("logout", Assert.Single(_users.Writes).Call);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_Caller_ReturnsCannotEnableSelfWithoutACall()
    {
        var caller = new StubCurrentUser(_tenantId);
        _users.User = StubTenantDirectory.CreateUser() with { Id = caller.UserId, Enabled = false };

        var result = await new EnableUserHandler(_users, caller, _logger)
            .Handle(new EnableUserCommand(caller.UserId), TestContext.Current.CancellationToken);

        Assert.Equal(IdentityErrors.CannotEnableSelf, result.Error);
        Assert.Empty(_users.Finds);
        Assert.Empty(_users.Writes);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_NoUserInTheTenant_ReturnsNotFoundWithoutAChange()
    {
        var result = await HandleAsync(Guid.NewGuid());

        Assert.Equal(IdentityErrors.UserNotFound, result.Error);
        Assert.Empty(_users.Writes);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_CallerWithoutTenant_ThrowsWithoutACall()
    {
        var handler = new EnableUserHandler(_users, new StubCurrentUser(null), _logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(new EnableUserCommand(Guid.NewGuid()), TestContext.Current.CancellationToken)
                .AsTask());

        Assert.Empty(_users.Finds);
    }

    private Task<Result> HandleAsync(Guid id) =>
        new EnableUserHandler(_users, new StubCurrentUser(_tenantId), _logger)
            .Handle(new EnableUserCommand(id), TestContext.Current.CancellationToken)
            .AsTask();
}
