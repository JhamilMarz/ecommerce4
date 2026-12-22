using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.ActivateTenant;
using Platform.Modules.Tenants.Features.SuspendTenant;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Tests.Features;

public sealed class StatusChangeConcurrencyTests(TenantsDatabase database) : IClassFixture<TenantsDatabase>
{
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(20);

    private readonly EnablementOrganizations _organizations = new();
    private readonly RecordingLogger<SuspendTenantHandler> _suspendLogger = new();
    private readonly RecordingLogger<ActivateTenantHandler> _activateLogger = new();
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OppositeChange_DuringTheOrganizationCall_LeavesOrganizationAndStatusAgreeing()
    {
        var id = await StoredTenants.AddAsync(database, "opposite", TenantStatus.Active);
        HoldFirstCall();

        var suspend = SuspendAsync(id);
        await _entered.Task.WaitAsync(_deadline, Cancellation);
        var activate = ActivateAsync(id);
        await WaitUntilBlockedOrDoneAsync(activate);
        _release.SetResult();

        Assert.True((await suspend).IsSuccess);
        Assert.True((await activate).IsSuccess);
        Assert.Equal([(id, false), (id, true)], _organizations.Calls);
        Assert.True(_organizations.Enabled);
        Assert.Equal(TenantStatus.Active, await StoredTenants.StatusAsync(database, id));
    }

    [Fact]
    public async Task IdenticalChanges_InParallel_LogTheChangeOnce()
    {
        var id = await StoredTenants.AddAsync(database, "identical", TenantStatus.Active);
        HoldFirstCall();

        var first = SuspendAsync(id);
        await _entered.Task.WaitAsync(_deadline, Cancellation);
        var second = SuspendAsync(id);
        await WaitUntilBlockedOrDoneAsync(second);
        _release.SetResult();

        Assert.True((await first).IsSuccess);
        Assert.True((await second).IsSuccess);
        Assert.Equal([(LogLevel.Information, $"Tenant {id} suspended")], _suspendLogger.Entries);
    }

    [Fact]
    public async Task FailedOrganizationCall_KeepsTheStatusAndReleasesTheLock()
    {
        var id = await StoredTenants.AddAsync(database, "released", TenantStatus.Active);
        HoldFirstCall();

        var failing = SuspendAsync(id);
        await _entered.Task.WaitAsync(_deadline, Cancellation);
        var waiting = ActivateAsync(id);
        await WaitUntilBlockedOrDoneAsync(waiting);
        _release.SetException(new HttpRequestException("down"));

        await Assert.ThrowsAsync<HttpRequestException>(() => failing);
        Assert.True((await waiting.WaitAsync(_deadline, Cancellation)).IsSuccess);
        Assert.Equal(TenantStatus.Active, await StoredTenants.StatusAsync(database, id));
        Assert.Empty(_suspendLogger.Entries);
        Assert.Empty(_activateLogger.Entries);
    }

    private void HoldFirstCall() =>
        _organizations.OnSetEnabled = () => _entered.TrySetResult() ? _release.Task : Task.CompletedTask;

    /// <summary>Returns once the request waits for a database lock, or has finished without waiting.</summary>
    private async Task WaitUntilBlockedOrDoneAsync(Task request)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        timeout.CancelAfter(_deadline);
        await using var scope = database.CreateScope();
        var db = TenantsDatabase.Context(scope);

        while (!request.IsCompleted)
        {
            var blocked = await db.Database
                .SqlQuery<int>($"""
                    SELECT count(*)::int AS "Value" FROM pg_stat_activity
                    WHERE datname = current_database() AND wait_event_type = 'Lock'
                    """)
                .SingleAsync(timeout.Token);
            if (blocked > 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }
    }

    private async Task<Result> SuspendAsync(Guid id)
    {
        await using var scope = database.CreateScope();
        var handler = new SuspendTenantHandler(TenantsDatabase.Context(scope), _organizations, _suspendLogger);

        return await handler.Handle(new SuspendTenantCommand(id), Cancellation);
    }

    private async Task<Result> ActivateAsync(Guid id)
    {
        await using var scope = database.CreateScope();
        var handler = new ActivateTenantHandler(TenantsDatabase.Context(scope), _organizations, _activateLogger);

        return await handler.Handle(new ActivateTenantCommand(id), Cancellation);
    }
}
