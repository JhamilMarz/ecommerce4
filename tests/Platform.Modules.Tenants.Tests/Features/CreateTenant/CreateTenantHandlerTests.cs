using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Modules.Tenants.Domain;
using Platform.Modules.Tenants.Features.CreateTenant;
using Platform.Modules.Tenants.Organizations;
using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Tests.Features.CreateTenant;

public sealed class CreateTenantHandlerTests(TenantsDatabase database) : IClassFixture<TenantsDatabase>
{
    private static readonly DateTimeOffset _now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private readonly StubOrganizations _organizations = new();
    private readonly RecordingLogger _logger = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Handle_NewKey_StoresActiveTenantWithTheOrganizationId()
    {
        var command = Command("new_key") with { ReferenceCurrency = "EUR" };

        var result = await HandleAsync(command);

        Assert.True(result.IsSuccess);
        Assert.Equal(new CreateTenantResponse(_organizations.Id, "new_key"), result.Value);
        Assert.Equal([("new_key", "Acme Inc")], _organizations.Calls);
        var expected = Tenant.Create(
            _organizations.Id, "new_key", "Acme Inc", "es", "America/La_Paz", "BOB", "EUR", _now);
        Assert.Equivalent(expected, Assert.Single(await StoredAsync("new_key")), strict: true);
    }

    [Fact]
    public async Task Handle_NoReferenceCurrency_StoresTheDefault()
    {
        await HandleAsync(Command("no_reference"));

        Assert.Equal("USD", Assert.Single(await StoredAsync("no_reference")).ReferenceCurrency);
    }

    [Fact]
    public async Task Handle_NewKey_LogsTheIdWithoutTheName()
    {
        await HandleAsync(Command("logged"));

        Assert.Equal([(LogLevel.Information, $"Tenant {_organizations.Id} created")], _logger.Entries);
    }

    [Fact]
    public async Task Handle_ExistingKey_ReturnsKeyTakenWithoutAnOrganizationCall()
    {
        await StoreAsync(TenantTests.Create(key: "existing"));

        var result = await HandleAsync(Command("existing"));

        Assert.True(result.IsFailure);
        Assert.Equal(TenantsErrors.KeyTaken, result.Error);
        Assert.Empty(_organizations.Calls);
        Assert.Empty(_logger.Entries);
    }

    /// <summary>
    /// The other request stores its tenant after the first check of this one: with the same organization, the
    /// primary key rejects the insert; with another one, the unique index does.
    /// </summary>
    [Theory]
    [InlineData("race_same_id", true)]
    [InlineData("race_other_id", false)]
    public async Task Handle_KeyStoredByParallelRequest_ReturnsKeyTaken(string key, bool sameId)
    {
        var winner = TenantTests.Create(id: sameId ? _organizations.Id : Guid.NewGuid(), key: key);
        _organizations.OnEnsure = () => StoreAsync(winner);

        var result = await HandleAsync(Command(key));

        Assert.True(result.IsFailure);
        Assert.Equal(TenantsErrors.KeyTaken, result.Error);
        Assert.Equal(winner.Id, Assert.Single(await StoredAsync(key)).Id);
        Assert.Empty(_logger.Entries);
    }

    private static CreateTenantCommand Command(string key) =>
        new(key, "Acme Inc", "es", "America/La_Paz", "BOB");

    private async Task<Result<CreateTenantResponse>> HandleAsync(CreateTenantCommand command)
    {
        await using var scope = database.CreateScope();
        var handler = new CreateTenantHandler(
            TenantsDatabase.Context(scope),
            _organizations,
            new FixedTimeProvider(),
            _logger);

        return await handler.Handle(command, Cancellation);
    }

    private async Task StoreAsync(Tenant tenant)
    {
        await using var scope = database.CreateScope();
        var db = TenantsDatabase.Context(scope);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(Cancellation);
    }

    private async Task<List<Tenant>> StoredAsync(string key)
    {
        await using var scope = database.CreateScope();

        return await TenantsDatabase.Context(scope).Tenants
            .AsNoTracking()
            .Where(tenant => tenant.Key == key)
            .ToListAsync(Cancellation);
    }

    private sealed class StubOrganizations : ITenantOrganizations
    {
        public Guid Id { get; } = Guid.NewGuid();

        public List<(string Key, string Name)> Calls { get; } = [];

        public Func<Task> OnEnsure { get; set; } = () => Task.CompletedTask;

        public async Task<Guid> EnsureAsync(string key, string name, CancellationToken cancellationToken)
        {
            Calls.Add((key, name));
            await OnEnsure();
            return Id;
        }

        public Task SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class RecordingLogger : ILogger<CreateTenantHandler>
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
