using Microsoft.Extensions.Logging;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.ActivateTenant;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Tests.Features.ActivateTenant;

public sealed class ActivateTenantHandlerTests(TenantsDatabase database) : IClassFixture<TenantsDatabase>
{
    private readonly EnablementOrganizations _organizations = new();
    private readonly RecordingLogger<ActivateTenantHandler> _logger = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Handle_SuspendedTenant_EnablesTheOrganizationBeforeStoringTheStatus()
    {
        var id = await StoredTenants.AddAsync(database, "suspended", TenantStatus.Suspended);
        TenantStatus? duringCall = null;
        _organizations.OnSetEnabled = async () => duringCall = await StoredTenants.StatusAsync(database, id);

        var result = await HandleAsync(id);

        Assert.True(result.IsSuccess);
        Assert.Equal([(id, true)], _organizations.Calls);
        Assert.Equal(TenantStatus.Suspended, duringCall);
        Assert.Equal(TenantStatus.Active, await StoredTenants.StatusAsync(database, id));
        Assert.Equal([(LogLevel.Information, $"Tenant {id} activated")], _logger.Entries);
    }

    [Fact]
    public async Task Handle_ActiveTenant_ChecksTheOrganizationWithoutAnEvent()
    {
        var id = await StoredTenants.AddAsync(database, "active", TenantStatus.Active);

        var result = await HandleAsync(id);

        Assert.True(result.IsSuccess);
        Assert.Equal([(id, true)], _organizations.Calls);
        Assert.Equal(TenantStatus.Active, await StoredTenants.StatusAsync(database, id));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_OrganizationCallFails_ThrowsAndKeepsTheStatus()
    {
        var id = await StoredTenants.AddAsync(database, "failing", TenantStatus.Suspended);
        _organizations.OnSetEnabled = () => throw new HttpRequestException("down");

        await Assert.ThrowsAsync<HttpRequestException>(() => HandleAsync(id));

        Assert.Equal(TenantStatus.Suspended, await StoredTenants.StatusAsync(database, id));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_UnknownId_ReturnsNotFoundWithoutAnOrganizationCall()
    {
        var result = await HandleAsync(Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(TenantsErrors.NotFound, result.Error);
        Assert.Empty(_organizations.Calls);
        Assert.Empty(_logger.Entries);
    }

    private async Task<Result> HandleAsync(Guid id)
    {
        await using var scope = database.CreateScope();
        var handler = new ActivateTenantHandler(TenantsDatabase.Context(scope), _organizations, _logger);

        return await handler.Handle(new ActivateTenantCommand(id), Cancellation);
    }
}
