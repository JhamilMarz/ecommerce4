using Microsoft.Extensions.Logging;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Features.ResendInvitation;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Tests.Features.ResendInvitation;

public sealed class ResendInvitationHandlerTests
{
    private static readonly Guid _tenantId = Guid.NewGuid();

    private readonly StubTenantDirectory _users = new();
    private readonly RecordingLogger<ResendInvitationHandler> _logger = new();

    [Fact]
    public async Task Handle_PendingUser_SendsTheInvitationAndLogsIt()
    {
        var user = StubTenantDirectory.CreateUser() with { Pending = true };
        _users.User = user;

        var result = await HandleAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal((_tenantId, user.Id), Assert.Single(_users.Finds));
        Assert.Equal(user.Id, Assert.Single(_users.Invited));
        Assert.Equal(
            [(LogLevel.Information, $"Invitation of user {user.Id} sent again in tenant {_tenantId}")],
            _logger.Entries);
    }

    [Theory]
    [InlineData(false, true, "IDENTITY.INVITATION_ACCEPTED")]
    [InlineData(false, false, "IDENTITY.INVITATION_ACCEPTED")]
    [InlineData(true, false, "IDENTITY.USER_DISABLED")]
    public async Task Handle_UserThatCannotBeInvited_ReturnsTheCodeWithoutAnEmail(
        bool pending,
        bool enabled,
        string code)
    {
        _users.User = StubTenantDirectory.CreateUser() with { Pending = pending, Enabled = enabled };

        var result = await HandleAsync(_users.User.Id);

        Assert.Equal(code, result.Error.Code);
        Assert.Empty(_users.Invited);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_NoUserInTheTenant_ReturnsNotFoundWithoutAnEmail()
    {
        var result = await HandleAsync(Guid.NewGuid());

        Assert.Equal(IdentityErrors.UserNotFound, result.Error);
        Assert.Empty(_users.Invited);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_EmailFails_ThrowsWithoutReportingItAsSent()
    {
        _users.User = StubTenantDirectory.CreateUser() with { Pending = true };
        _users.EmailFailure = new HttpRequestException("x");

        await Assert.ThrowsAsync<HttpRequestException>(() => HandleAsync(_users.User.Id));

        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_CallerWithoutTenant_ThrowsWithoutACall()
    {
        var handler = new ResendInvitationHandler(_users, new StubCurrentUser(null), _logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(new ResendInvitationCommand(Guid.NewGuid()), TestContext.Current.CancellationToken)
                .AsTask());

        Assert.Empty(_users.Finds);
    }

    private Task<Result> HandleAsync(Guid id) =>
        new ResendInvitationHandler(_users, new StubCurrentUser(_tenantId), _logger)
            .Handle(new ResendInvitationCommand(id), TestContext.Current.CancellationToken)
            .AsTask();
}
