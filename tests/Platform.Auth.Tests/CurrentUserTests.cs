using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.SharedKernel.Results;
using Platform.Testing;

namespace Platform.Auth.Tests;

public sealed class CurrentUserTests : IDisposable
{
    private static readonly Guid _tenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly FakeJwtIssuer _issuer = new();

    public static TheoryData<string, object?> NoTenantCases => new()
    {
        { "zero organizations", null },
        { "two organizations", new Dictionary<string, object>
            {
                ["acme"] = new Dictionary<string, object> { ["id"] = _tenantId.ToString() },
                ["globex"] = new Dictionary<string, object> { ["id"] = _tenantId.ToString() },
            } },
        { "empty object", new Dictionary<string, object>() },
        { "malformed json", "{not json" },
        { "json array", "[1,2]" },
        { "uppercase key", Org("Acme", _tenantId.ToString()) },
        { "hyphen key", Org("acme-corp", _tenantId.ToString()) },
        { "short key", Org("ab", _tenantId.ToString()) },
        { "long key", Org(new string('a', 31), _tenantId.ToString()) },
        { "missing id", new Dictionary<string, object> { ["acme"] = new Dictionary<string, object>() } },
        { "invalid id", Org("acme", "not-a-guid") },
        { "empty guid id", Org("acme", Guid.Empty.ToString()) },
        { "numeric id", new Dictionary<string, object> { ["acme"] = new Dictionary<string, object> { ["id"] = 7 } } },
    };

    [Fact]
    public async Task Should_ExposeTypedUser_When_TokenIsTenantUser()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var userId = Guid.NewGuid();
        Guid[] roles = [Guid.NewGuid(), Guid.NewGuid()];
        var token = _issuer.CreateTenantUserToken(userId, "acme_1", _tenantId, roles, "es-BO", "America/La_Paz");

        var me = await GetMeAsync(app, AuthTestApp.MePath, token);

        Assert.True(me.IsAuthenticated);
        Assert.Equal(userId, me.UserId);
        Assert.Equal(new AuthTestApp.TenantDto("acme_1", _tenantId), me.Tenant);
        Assert.Equal(roles.Order(), me.RoleIds.Order());
        Assert.Equal("es-BO", me.Locale);
        Assert.Equal("America/La_Paz", me.TimeZone);
        Assert.False(me.IsPlatformAdmin);
    }

    [Theory]
    [MemberData(nameof(NoTenantCases))]
    public async Task Should_GiveNoTenant_When_OrganizationIsNotUsable(string name, object? organization)
    {
        Assert.NotNull(name);
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var claims = new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString() };
        if (organization is not null)
        {
            claims["organization"] = organization;
        }

        var me = await GetMeAsync(app, AuthTestApp.MePath, _issuer.CreateToken(claims));

        Assert.True(me.IsAuthenticated);
        Assert.Null(me.Tenant);
    }

    [Theory]
    [InlineData("zero")]
    [InlineData("malformed")]
    [InlineData("invalid-key")]
    [InlineData("invalid-id")]
    public async Task Should_LogWarningOnceWithUserIdOnly_When_TokenHasNoTenant(string kind)
    {
        using var logs = new WarningLogProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs);
        var userId = Guid.NewGuid();
        var claims = new Dictionary<string, object> { ["sub"] = userId.ToString() };
        switch (kind)
        {
            case "malformed":
                claims["organization"] = "{secret-claim-value";
                break;
            case "invalid-key":
                claims["organization"] = Org("Secret-Key", _tenantId.ToString());
                break;
            case "invalid-id":
                claims["organization"] = Org("acme", "secret-claim-value");
                break;
        }

        var token = _issuer.CreateToken(claims);
        await GetMeAsync(app, AuthTestApp.MePath, token);

        var warning = Assert.Single(logs.Warnings);
        Assert.Contains(userId.ToString(), warning, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-claim-value", warning, StringComparison.Ordinal);
        Assert.DoesNotContain(token, warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_NotLogWarning_When_TokenHasTenant()
    {
        using var logs = new WarningLogProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs);

        await GetMeAsync(app, AuthTestApp.MePath, _issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", _tenantId));

        Assert.Empty(logs.Warnings);
    }

    [Fact]
    public async Task Should_BePlatformAdminWithoutTenant_When_RealmRolesHavePlatformAdmin()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var userId = Guid.NewGuid();

        var me = await GetMeAsync(app, AuthTestApp.MePath, _issuer.CreatePlatformAdminToken(userId));

        Assert.True(me.IsPlatformAdmin);
        Assert.Equal(userId, me.UserId);
        Assert.Null(me.Tenant);
    }

    [Fact]
    public async Task Should_NotLogWarning_When_UserIsPlatformAdminWithoutTenant()
    {
        using var logs = new WarningLogProvider();
        await using var app = await AuthTestApp.StartAsync(_issuer, logs);

        var me = await GetMeAsync(app, AuthTestApp.MePath, _issuer.CreatePlatformAdminToken(Guid.NewGuid()));

        Assert.True(me.IsPlatformAdmin);
        Assert.Null(me.Tenant);
        Assert.Empty(logs.Warnings);
    }

    [Fact]
    public async Task Should_NotBePlatformAdmin_When_PlatformAdminIsOnlyInRoles()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var claims = new Dictionary<string, object>
        {
            ["sub"] = Guid.NewGuid().ToString(),
            ["roles"] = new[] { "platform-admin" },
            ["organization"] = Org("acme", _tenantId.ToString()),
        };

        var me = await GetMeAsync(app, AuthTestApp.MePath, _issuer.CreateToken(claims));

        Assert.False(me.IsPlatformAdmin);
        Assert.Empty(me.RoleIds);
    }

    [Fact]
    public async Task Should_ReadRoleIds_When_RolesIsASingleString()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var roleId = Guid.NewGuid();
        var claims = new Dictionary<string, object>
        {
            ["sub"] = Guid.NewGuid().ToString(),
            ["roles"] = roleId.ToString(),
        };

        var me = await GetMeAsync(app, AuthTestApp.MePath, _issuer.CreateToken(claims));

        Assert.Equal([roleId], me.RoleIds);
    }

    [Fact]
    public async Task Should_GiveEmptyUser_When_RequestIsAnonymous()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);

        var me = await GetMeAsync(app, AuthTestApp.AnonymousMePath, token: null);

        Assert.False(me.IsAuthenticated);
        Assert.Equal(Guid.Empty, me.UserId);
        Assert.Null(me.Tenant);
        Assert.Empty(me.RoleIds);
        Assert.Null(me.Locale);
        Assert.Null(me.TimeZone);
        Assert.False(me.IsPlatformAdmin);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public async Task Should_ReturnUnauthorizedProblem_When_SubIsNotAGuid(string sub)
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var token = _issuer.CreateToken(new Dictionary<string, object> { ["sub"] = sub });

        using var response = await AuthenticationTests.SendAsync(app, AuthTestApp.MePath, token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(GeneralErrorCodes.Unauthorized, body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Should_ReturnUnauthorizedProblem_When_SubIsMissing()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);
        var token = _issuer.CreateToken(new Dictionary<string, object> { ["locale"] = "es" });

        using var response = await AuthenticationTests.SendAsync(app, AuthTestApp.MePath, token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    public void Dispose() => _issuer.Dispose();

    private static Dictionary<string, object> Org(string key, string id) =>
        new() { [key] = new Dictionary<string, object> { ["id"] = id } };

    private static async Task<AuthTestApp.MeDto> GetMeAsync(
        Microsoft.AspNetCore.Builder.WebApplication app,
        string path,
        string? token)
    {
        using var response = await AuthenticationTests.SendAsync(app, path, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<AuthTestApp.MeDto>(TestContext.Current.CancellationToken);
        return Assert.IsType<AuthTestApp.MeDto>(me);
    }

    /// <summary>Keeps the Warning and above messages of the current user (the host logs unrelated warnings).</summary>
    private sealed class WarningLogProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _warnings = new();

        public IReadOnlyCollection<string> Warnings => _warnings;

        public ILogger CreateLogger(string categoryName) =>
            categoryName == "Platform.Auth.CurrentUser" ? new WarningLogger(_warnings) : NullLogger.Instance;

        public void Dispose()
        {
        }

        private sealed class WarningLogger(ConcurrentQueue<string> warnings) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= LogLevel.Warning)
                {
                    warnings.Enqueue(formatter(state, exception) + exception);
                }
            }
        }
    }
}
