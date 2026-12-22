using Microsoft.Extensions.Logging;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.SuspendTenant;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Tests.Features.SuspendTenant;

public sealed class SuspendTenantHandlerTests(TenantsDatabase database) : IClassFixture<TenantsDatabase>
{
    private readonly EnablementOrganizations _organizations = new();
    private readonly RecordingLogger<SuspendTenantHandler> _logger = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Handle_ActiveTenant_DisablesTheOrganizationBeforeStoringTheStatus()
    {
        var id = await StoredTenants.AddAsync(database, "active", TenantStatus.Active);
        TenantStatus? duringCall = null;
        _organizations.OnSetEnabled = async () => duringCall = await StoredTenants.StatusAsync(database, id);

        var result = await HandleAsync(id);

        Assert.True(result.IsSuccess);
        Assert.Equal([(id, false)], _organizations.Calls);
        Assert.Equal(TenantStatus.Active, duringCall);
        Assert.Equal(TenantStatus.Suspended, await StoredTenants.StatusAsync(database, id));
        Assert.Equal([(LogLevel.Information, $"Tenant {id} suspended")], _logger.Entries);
    }

    [Fact]
    public async Task Handle_SuspendedTenant_ChecksTheOrganizationWithoutAnEvent()
    {
        var id = await StoredTenants.AddAsync(database, "suspended", TenantStatus.Suspended);

        var result = await HandleAsync(id);

        Assert.True(result.IsSuccess);
        Assert.Equal([(id, false)], _organizations.Calls);
        Assert.Equal(TenantStatus.Suspended, await StoredTenants.StatusAsync(database, id));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Handle_OrganizationCallFails_ThrowsAndKeepsTheStatus()
    {
        var id = await StoredTenants.AddAsync(database, "failing", TenantStatus.Active);
        _organizations.OnSetEnabled = () => throw new HttpRequestException("down");

        await Assert.ThrowsAsync<HttpRequestException>(() => HandleAsync(id));

        Assert.Equal(TenantStatus.Active, await StoredTenants.StatusAsync(database, id));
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
        var handler = new SuspendTenantHandler(TenantsDatabase.Context(scope), _organizations, _logger);

        return await handler.Handle(new SuspendTenantCommand(id), Cancellation);
    }
}
