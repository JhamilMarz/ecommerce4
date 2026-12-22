using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Auth.Tests;

public sealed class PermissionCheckerTests
{
    private const string Permission = "products.items.read";

    private static readonly Guid _tenantA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid _tenantB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid _roleId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _otherRoleId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task Should_GrantPermission_When_RoleMapsToIt()
    {
        var source = new CountingSource();
        await using var provider = Build(source);

        var result = await Check(provider, _tenantA, [_roleId], Permission);

        Assert.True(result);
    }

    [Theory]
    [InlineData("products.items.write")]
    [InlineData("products.items.delete")]
    public async Task Should_DenyPermission_When_RoleDoesNotMapToIt(string permission)
    {
        await using var provider = Build(new CountingSource());

        Assert.False(await Check(provider, _tenantA, [_roleId], permission));
    }

    [Fact]
    public async Task Should_Deny_When_RoleIdIsUnknown()
    {
        await using var provider = Build(new CountingSource());

        Assert.False(await Check(provider, _tenantA, [Guid.NewGuid()], Permission));
    }

    [Fact]
    public async Task Should_Deny_When_UserHasNoTenant()
    {
        var source = new CountingSource();
        await using var provider = Build(source);

        Assert.False(await Check(provider, null, [_roleId], Permission));
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public async Task Should_NotCallSourceTwice_When_SameTenantWithinTtl()
    {
        var source = new CountingSource();
        await using var provider = Build(source);

        await Check(provider, _tenantA, [_roleId], Permission);
        await Check(provider, _tenantA, [_roleId], "products.items.write");

        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task Should_CallSourceOnce_When_FirstChecksAreConcurrent()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new CountingSource { Gate = gate.Task };
        await using var provider = Build(source);

        using var inFlight = new CountdownEvent(10);
        var checks = Enumerable.Range(0, 10)
            .Select(_ => Task.Run(
                () =>
                {
                    // Returns once the check is suspended on the pending source call.
                    var check = Check(provider, _tenantA, [_roleId], Permission);
                    inFlight.Signal();
                    return check;
                },
                TestContext.Current.CancellationToken))
            .ToArray();
        Assert.True(inFlight.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        await source.Started.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        gate.SetResult();
        var results = await Task.WhenAll(checks);

        Assert.All(results, Assert.True);
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task Should_KeepSeparateEntries_When_TenantsDiffer()
    {
        var source = new CountingSource();
        await using var provider = Build(source);

        Assert.True(await Check(provider, _tenantA, [_roleId], Permission));
        Assert.False(await Check(provider, _tenantB, [_roleId], Permission));

        Assert.Equal([_tenantA, _tenantB], source.Tenants);
    }

    [Fact]
    public async Task Should_PropagateAndNotCache_When_SourceThrows()
    {
        var source = new CountingSource { FailNext = true };
        await using var provider = Build(source);

        await Assert.ThrowsAsync<TimeoutException>(() => Check(provider, _tenantA, [_roleId], Permission));
        var result = await Check(provider, _tenantA, [_roleId], Permission);

        Assert.True(result);
        Assert.Equal(2, source.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("products.items")]
    [InlineData("products.items.read.all")]
    [InlineData("Products.items.read")]
    [InlineData("products.items.READ")]
    [InlineData("products..read")]
    [InlineData("products.items.re ad")]
    [InlineData("products.items.read\n")]
    public async Task Should_Throw_When_PermissionNameIsMalformed(string permission)
    {
        await using var provider = Build(new CountingSource());

        await Assert.ThrowsAsync<ArgumentException>(() => Check(provider, _tenantA, [_roleId], permission));
    }

    [Fact]
    public async Task Should_UseFiveMinutes_When_TtlIsNotConfigured()
    {
        var cache = new CapturingCache();
        await using var provider = Build(new CountingSource(), cache);

        await Check(provider, _tenantA, [_roleId], Permission);

        Assert.Equal(TimeSpan.FromMinutes(5), cache.Options?.Expiration);
        Assert.Equal(TimeSpan.FromMinutes(5), cache.Options?.LocalCacheExpiration);
    }

    [Fact]
    public async Task Should_UseConfiguredTtl_When_OptionIsSet()
    {
        var cache = new CapturingCache();
        await using var provider = Build(new CountingSource(), cache, "00:01:30");

        await Check(provider, _tenantA, [_roleId], Permission);

        Assert.Equal(TimeSpan.FromSeconds(90), cache.Options?.Expiration);
        Assert.Equal(TimeSpan.FromSeconds(90), cache.Options?.LocalCacheExpiration);
    }

    [Fact]
    public void Should_FailStartupNamingTheKey_When_TtlIsNotPositive()
    {
        var validator = new PlatformAuthOptionsValidator(new FakeEnvironment());

        var result = validator.Validate(
            null,
            new PlatformAuthOptions
            {
                Authority = "https://fake-issuer.test/realms/platform",
                Audience = "platform-api",
                PermissionCacheTtl = TimeSpan.Zero,
            });

        Assert.True(result.Failed);
        Assert.Contains("Platform:Auth:PermissionCacheTtl", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_ThrowNamingSource_When_NoSourceIsRegistered()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        services.AddSingleton<ICurrentUser>(new FakeUser(_tenantA, [_roleId]));
        services.AddOptions<PlatformAuthOptions>();
        services.AddScoped<IPermissionChecker, PermissionChecker>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var checker = scope.ServiceProvider.GetRequiredService<IPermissionChecker>();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => checker.HasPermissionAsync(Permission, TestContext.Current.CancellationToken));

        Assert.Contains(nameof(IPermissionSource), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_RegisterCheckerAndHybridCache_When_AddPlatformAuthRuns()
    {
        var builder = AuthTestApp.CreateBuilder();
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();

        Assert.IsType<PermissionChecker>(scope.ServiceProvider.GetRequiredService<IPermissionChecker>());
        Assert.NotNull(app.Services.GetService<HybridCache>());
    }

    private static ServiceProvider Build(CountingSource source, HybridCache? cache = null, string? ttl = null)
    {
        var services = new ServiceCollection();
        var settings = new Dictionary<string, string?>();
        if (ttl is not null)
        {
            settings["Platform:Auth:PermissionCacheTtl"] = ttl;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        services.AddOptions<PlatformAuthOptions>().Bind(configuration.GetSection(PlatformAuthOptions.SectionName));
        services.AddHybridCache();
        if (cache is CapturingCache capturing)
        {
            capturing.Attach(services.BuildServiceProvider());

            // Registered by factory so the container disposes it (and the inner provider) with the provider.
            services.AddSingleton<HybridCache>(_ => capturing);
        }

        services.AddSingleton<IPermissionSource>(source);
        services.AddScoped<IPermissionChecker, PermissionChecker>();
        services.AddScoped<CurrentUserHolder>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUserHolder>().User);
        return services.BuildServiceProvider();
    }

    private static async Task<bool> Check(ServiceProvider provider, Guid? tenantId, Guid[] roles, string permission)
    {
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentUserHolder>().User = new FakeUser(tenantId, roles);
        return await scope.ServiceProvider.GetRequiredService<IPermissionChecker>()
            .HasPermissionAsync(permission, TestContext.Current.CancellationToken);
    }

    private sealed class CurrentUserHolder
    {
        public ICurrentUser User { get; set; } = new FakeUser(null, []);
    }

    private sealed class FakeUser(Guid? tenantId, Guid[] roles) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public Guid UserId => Guid.NewGuid();

        public CurrentTenant? Tenant => tenantId is { } id ? new CurrentTenant("acme", id) : null;

        public IReadOnlyList<Guid> RoleIds => roles;

        public string? Locale => null;

        public string? TimeZone => null;

        public bool IsPlatformAdmin => false;
    }

    private sealed class CountingSource : IPermissionSource
    {
        private int _calls;
        private int _fail;
        private readonly List<Guid> _tenants = [];
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => Volatile.Read(ref _calls);

        /// <summary>When set, the source waits for it before answering.</summary>
        public Task? Gate { get; init; }

        /// <summary>Completes when the first call reaches the source.</summary>
        public Task Started => _started.Task;

        public bool FailNext
        {
            init => _fail = value ? 1 : 0;
        }

        public IReadOnlyList<Guid> Tenants
        {
            get
            {
                lock (_tenants)
                {
                    return [.. _tenants];
                }
            }
        }

        public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> GetRolePermissionsAsync(
            Guid tenantId,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            lock (_tenants)
            {
                _tenants.Add(tenantId);
            }

            _started.TrySetResult();
            if (Gate is not null)
            {
                await Gate.WaitAsync(cancellationToken);
            }

            if (Interlocked.Exchange(ref _fail, 0) == 1)
            {
                throw new TimeoutException("source down");
            }

            // Only tenant A grants the permission.
            return tenantId == _tenantA
                ? new Dictionary<Guid, IReadOnlySet<string>>
                {
                    [_roleId] = new HashSet<string> { Permission },
                    [_otherRoleId] = new HashSet<string> { "products.items.write" },
                }
                : new Dictionary<Guid, IReadOnlySet<string>>();
        }
    }

    private sealed class CapturingCache : HybridCache, IDisposable
    {
        private ServiceProvider? _owner;

        public HybridCache Inner { get; private set; } = null!;

        public void Attach(ServiceProvider owner)
        {
            _owner = owner;
            Inner = owner.GetRequiredService<HybridCache>();
        }

        public void Dispose() => _owner?.Dispose();

        public HybridCacheEntryOptions? Options { get; private set; }

        public override ValueTask<T> GetOrCreateAsync<TState, T>(
            string key,
            TState state,
            Func<TState, CancellationToken, ValueTask<T>> factory,
            HybridCacheEntryOptions? options = null,
            IEnumerable<string>? tags = null,
            CancellationToken cancellationToken = default)
        {
            Options = options;
            return Inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
        }

        public override ValueTask SetAsync<T>(
            string key,
            T value,
            HybridCacheEntryOptions? options = null,
            IEnumerable<string>? tags = null,
            CancellationToken cancellationToken = default) =>
            Inner.SetAsync(key, value, options, tags, cancellationToken);

        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) =>
            Inner.RemoveAsync(key, cancellationToken);

        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) =>
            Inner.RemoveByTagAsync(tag, cancellationToken);
    }

    private sealed class FakeEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";

        public string ApplicationName { get; set; } = "tests";

        public string ContentRootPath { get; set; } = "/";

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
