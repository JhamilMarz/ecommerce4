using Microsoft.Extensions.Logging;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Features.DisableUser;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Tests.Features.DisableUser;

public sealed class DisableUserHandlerTests
{
    private static readonly Guid _tenantId = Guid.NewGuid();

    private readonly StubTenantDirectory _users = new();
    private readonly RecordingLogger<DisableUserHandler> _logger = new();
    private readonly StubCurrentUser _caller = new(_tenantId);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_UserOfTheTenant_DisablesThenEndsSessionsAndLogsAChange(bool enabled)
    {
        var user = StubTenantDirectory.CreateUser() with { Enabled = enabled };
        _users.User = user;

        var result = await HandleAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal((_tenantId, user.Id), Assert.Single(_users.Finds));
        Assert.Equal(
            [("disable", user.Id), ("logout", user.Id)],
            _users.Writes.Select(write => (write.Call, write.UserId)));
        Assert.Equal(
            enabled ? [(LogLevel.Information, $"User {user.Id} disabled in tenant {_tenantId}")] : [],
            _logger.Entries);
    }

    [Fact]
    public async Task Handle_RequestCancelled_WritesAreNotCancelled()
    {
        _users.User = StubTenantDirectory.CreateUser();

        await new DisableUserHandler(_users, _caller, _logger)
            .Handle(new DisableUserCommand(_users.User.Id), new CancellationToken(canceled: true));

        Assert.Equal(
            [CancellationToken.None, CancellationToken.None],
            _users.Writes.Select(write => write.Cancellation));
    }

    [Fact]
    public async Task Handle_SessionsNotEnded_ThrowsAfterLoggingTheChange()
    {
        _users.User = StubTenantDirectory.CreateUser();
        _users.SessionsFailure = new HttpRequestException("x");

        await Assert.ThrowsAsync<HttpRequestException>(() => HandleAsync(_users.User.Id));

        Assert.Single(_logger.Entries);
    }

    [Fact]
    public async Task Handle_Caller_ReturnsCannotDisableSelfWithoutACall()
    {
        var result = await HandleAsync(_caller.UserId);

        Assert.Equal(IdentityErrors.CannotDisableSelf, result.Error);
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
        var handler = new DisableUserHandler(_users, new StubCurrentUser(null), _logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(new DisableUserCommand(Guid.NewGuid()), TestContext.Current.CancellationToken)
                .AsTask());

        Assert.Empty(_users.Finds);
    }

    private Task<Result> HandleAsync(Guid id) =>
        new DisableUserHandler(_users, _caller, _logger)
            .Handle(new DisableUserCommand(id), TestContext.Current.CancellationToken)
            .AsTask();
}
