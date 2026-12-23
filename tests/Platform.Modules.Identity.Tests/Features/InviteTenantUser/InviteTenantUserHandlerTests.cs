using Microsoft.Extensions.Logging.Abstractions;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Features;
using Platform.Modules.Identity.Features.InviteTenantUser;
using Platform.Modules.Identity.Users;

namespace Platform.Modules.Identity.Tests.Features.InviteTenantUser;

public sealed class InviteTenantUserHandlerTests
{
    private static readonly InviteTenantUserCommand _command =
        new(Guid.NewGuid(), "ana@acme.test", "Ana", "Rojas", "es", "America/La_Paz");

    private readonly StubUsers _users = new();

    [Fact]
    public async Task Handle_ActiveTenant_AddsTheUserToThatTenantAndSendsTheInvitation()
    {
        var result = await HandleAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(new InviteUserResponse(_users.Id, InvitationSent: true), result.Value);
        Assert.Equal(
            (_command.TenantId, new NewTenantUser("ana@acme.test", "Ana", "Rojas", "es", "America/La_Paz")),
            Assert.Single(_users.Added));
        Assert.Equal(_users.Id, Assert.Single(_users.Invited));
    }

    [Theory]
    [InlineData(null, "IDENTITY.TENANT_NOT_FOUND")]
    [InlineData(false, "IDENTITY.TENANT_SUSPENDED")]
    public async Task Handle_TenantNotActive_FailsWithoutCreatingAUser(bool? active, string code)
    {
        _users.Active = active;

        var result = await HandleAsync();

        Assert.True(result.IsFailure);
        Assert.Equal(code, result.Error.Code);
        Assert.Empty(_users.Added);
        Assert.Empty(_users.Invited);
    }

    [Fact]
    public async Task Handle_EmailInUse_ReturnsEmailTakenWithoutAnInvitation()
    {
        _users.EmailTaken = true;

        var result = await HandleAsync();

        Assert.True(result.IsFailure);
        Assert.Equal(IdentityErrors.EmailTaken, result.Error);
        Assert.Empty(_users.Invited);
    }

    private Task<SharedKernel.Results.Result<InviteUserResponse>> HandleAsync() =>
        new InviteTenantUserHandler(_users, NullLogger<InviteTenantUserHandler>.Instance)
            .Handle(_command, TestContext.Current.CancellationToken)
            .AsTask();

    private sealed class StubUsers : ITenantUsers
    {
        public Guid Id { get; } = Guid.NewGuid();

        public bool? Active { get; set; } = true;

        public bool EmailTaken { get; set; }

        public List<(Guid TenantId, NewTenantUser User)> Added { get; } = [];

        public List<Guid> Invited { get; } = [];

        public Task<bool?> IsTenantActiveAsync(Guid tenantId, CancellationToken cancellationToken)
        {
            Assert.Equal(_command.TenantId, tenantId);
            return Task.FromResult(Active);
        }

        public Task<Guid?> AddAsync(Guid tenantId, NewTenantUser user, CancellationToken cancellationToken)
        {
            Added.Add((tenantId, user));
            return Task.FromResult<Guid?>(EmailTaken ? null : Id);
        }

        public Task SendInvitationAsync(Guid userId, CancellationToken cancellationToken)
        {
            Invited.Add(userId);
            return Task.CompletedTask;
        }

        public Task<TenantUser?> FindAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TenantUserList> ListAsync(
            Guid tenantId,
            string? search,
            int page,
            int pageSize,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task UpdateAsync(Guid userId, TenantUserProfile profile, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SetEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task EndSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
