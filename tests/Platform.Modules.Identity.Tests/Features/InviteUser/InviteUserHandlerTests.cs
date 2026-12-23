using System.Net;
using Microsoft.Extensions.Logging;
using Platform.Modules.Identity.Domain;
using Platform.Modules.Identity.Features;
using Platform.Modules.Identity.Features.InviteUser;
using Platform.Modules.Identity.Users;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Tests.Features.InviteUser;

public sealed class InviteUserHandlerTests
{
    private static readonly Guid _tenantId = Guid.NewGuid();
    private static readonly InviteUserCommand _command = new("ana@acme.test", "Ana", "Rojas", "es", "America/La_Paz");

    private readonly StubUsers _users = new();
    private readonly RecordingLogger _logger = new();

    [Fact]
    public async Task Handle_NewEmail_AddsTheUserToTheTenantOfTheCallerAndSendsTheInvitation()
    {
        var result = await HandleAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(new InviteUserResponse(_users.Id, InvitationSent: true), result.Value);
        Assert.Equal(
            (_tenantId, new NewTenantUser("ana@acme.test", "Ana", "Rojas", "es", "America/La_Paz")),
            Assert.Single(_users.Added));
        Assert.Equal(_users.Id, Assert.Single(_users.Invited));
        Assert.Equal(
            [(LogLevel.Information, $"User {_users.Id} invited to tenant {_tenantId}")],
            _logger.Entries);
    }

    [Fact]
    public async Task Handle_EmailInUse_ReturnsEmailTakenWithoutAnInvitation()
    {
        _users.EmailTaken = true;

        var result = await HandleAsync();

        Assert.True(result.IsFailure);
        Assert.Equal(IdentityErrors.EmailTaken, result.Error);
        Assert.Empty(_users.Invited);
        Assert.Empty(_logger.Entries);
    }

    public static TheoryData<Exception, string> EmailFailures => new()
    {
        { new HttpRequestException("x", null, HttpStatusCode.InternalServerError), "500" },
        { new HttpRequestException("x"), "(null)" },
        { new TaskCanceledException("x", new TimeoutException()), "(null)" },
    };

    [Theory]
    [MemberData(nameof(EmailFailures), DisableDiscoveryEnumeration = true)]
    public async Task Handle_EmailFails_ReturnsTheUserAndWarnsOnce(Exception failure, string status)
    {
        _users.EmailFailure = failure;

        var result = await HandleAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(new InviteUserResponse(_users.Id, InvitationSent: false), result.Value);
        Assert.Equal(
            $"Invitation email of user {_users.Id} not sent, identity provider status {status}",
            Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning).Message);
    }

    [Fact]
    public async Task Handle_RequestAborted_DoesNotReportAFailedEmail()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        _users.EmailFailure = new OperationCanceledException(aborted.Token);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => CreateHandler().Handle(_command, aborted.Token).AsTask());

        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Handle_CallerWithoutTenant_ThrowsWithoutACall()
    {
        var handler = new InviteUserHandler(_users, new StubCurrentUser(null), _logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(_command, TestContext.Current.CancellationToken).AsTask());

        Assert.Empty(_users.Added);
    }

    private Task<Result<InviteUserResponse>> HandleAsync() =>
        CreateHandler().Handle(_command, TestContext.Current.CancellationToken).AsTask();

    private InviteUserHandler CreateHandler() => new(_users, new StubCurrentUser(_tenantId), _logger);

    private sealed class StubUsers : ITenantUsers
    {
        public Guid Id { get; } = Guid.NewGuid();

        public bool EmailTaken { get; set; }

        public Exception? EmailFailure { get; set; }

        public List<(Guid TenantId, NewTenantUser User)> Added { get; } = [];

        public List<Guid> Invited { get; } = [];

        public Task<bool?> IsTenantActiveAsync(Guid tenantId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Guid?> AddAsync(Guid tenantId, NewTenantUser user, CancellationToken cancellationToken)
        {
            Added.Add((tenantId, user));
            return Task.FromResult<Guid?>(EmailTaken ? null : Id);
        }

        public Task SendInvitationAsync(Guid userId, CancellationToken cancellationToken)
        {
            Invited.Add(userId);
            return EmailFailure is null ? Task.CompletedTask : Task.FromException(EmailFailure);
        }

        public Task UpdateAsync(Guid userId, TenantUserProfile profile, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SetEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task EndSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TenantUser?> FindAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TenantUserList> ListAsync(
            Guid tenantId,
            string? search,
            int page,
            int pageSize,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingLogger : ILogger<InviteUserHandler>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception)));
    }
}
