using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.ActivateTenant;
using Platform.Modules.Tenants.Features.SuspendTenant;
using Platform.Modules.Tenants.Features.UpdateTenantSettings;
using Platform.Modules.Tenants.Persistence;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Tests.Features;

public sealed class TenantLockTimeoutTests(TenantsDatabase database) : IClassFixture<TenantsDatabase>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Changes_WhileTheRowIsLocked_ReturnBusyWithoutChangingAnything()
    {
        var id = await StoredTenants.AddAsync(database, "busy", TenantStatus.Active);
        var organizations = new EnablementOrganizations();
        await using var holder = database.CreateScope();
        var holderDb = TenantsDatabase.Context(holder);
        await using var transaction = await holderDb.Database.BeginTransactionAsync(Cancellation);
        Assert.True((await holderDb.LockTenantAsync(id, Cancellation)).IsSuccess);

        await using var suspend = database.CreateScope();
        await using var activate = database.CreateScope();
        await using var update = database.CreateScope();
        var results = await Task.WhenAll(
            new SuspendTenantHandler(
                    TenantsDatabase.Context(suspend),
                    organizations,
                    NullLogger<SuspendTenantHandler>.Instance)
                .Handle(new SuspendTenantCommand(id), Cancellation)
                .AsTask(),
            new ActivateTenantHandler(
                    TenantsDatabase.Context(activate),
                    organizations,
                    NullLogger<ActivateTenantHandler>.Instance)
                .Handle(new ActivateTenantCommand(id), Cancellation)
                .AsTask(),
            new UpdateTenantSettingsHandler(
                    TenantsDatabase.Context(update),
                    new StubCurrentUser(id),
                    NullLogger<UpdateTenantSettingsHandler>.Instance)
                .Handle(new UpdateTenantSettingsCommand("en", "America/Sao_Paulo", "BRL", "EUR"), Cancellation)
                .AsTask());

        Assert.All(results, result => Assert.Equal(TenantsErrors.Busy, AssertFailure(result)));
        Assert.Empty(organizations.Calls);
        Assert.Equal(TenantStatus.Active, await StoredTenants.StatusAsync(database, id));
    }

    [Fact]
    public async Task LockTimeout_IsShorterThanTheCommandTimeout()
    {
        await using var scope = database.CreateScope();
        var connection = TenantsDatabase.Context(scope).Database.GetDbConnection();
        await using var command = connection.CreateCommand();

        Assert.InRange(
            TenantLocking.LockTimeout,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(command.CommandTimeout - 1));
    }

    private static Error AssertFailure(Result result)
    {
        Assert.True(result.IsFailure);
        return result.Error;
    }
}
