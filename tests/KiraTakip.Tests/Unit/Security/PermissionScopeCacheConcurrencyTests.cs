using System.Collections.Concurrent;
using Castle.DynamicProxy;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Spaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

public class PermissionScopeCacheConcurrencyTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task GetAsync_WithoutInvalidation_CachesLoadedValue()
    {
        using var fixture = new CacheFixture();

        var first = await fixture.Cache.GetAsync("user-a");
        var second = await fixture.Cache.GetAsync("user-a");

        Assert.Equal(["/1/"], first.SpaceRootPaths);
        Assert.Equal(["/1/"], second.SpaceRootPaths);
        Assert.Equal(1, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task Invalidate_DuringMissLoad_LateSetDoesNotCacheStaleValue()
    {
        using var fixture = new CacheFixture();
        var gate = fixture.Loader.Hold();
        var staleLoad = fixture.Cache.GetAsync("user-a");
        await gate.Entered.Task.WaitAsync(Timeout);

        fixture.Cache.Invalidate("user-a");
        gate.Release.SetResult();
        var stale = await staleLoad.WaitAsync(Timeout);

        Assert.Equal(["/1/"], stale.SpaceRootPaths);

        var fresh = await fixture.Cache.GetAsync("user-a");
        Assert.Equal(["/2/"], fresh.SpaceRootPaths);
        Assert.Equal(2, fixture.Loader.LoadCalls);

        var cached = await fixture.Cache.GetAsync("user-a");
        Assert.Equal(["/2/"], cached.SpaceRootPaths);
        Assert.Equal(2, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task InvalidateMany_DuringMissLoad_StaleValueIsNotCachedOnlyForListedUsers()
    {
        using var fixture = new CacheFixture();
        var gateA = fixture.Loader.Hold();
        var loadA = fixture.Cache.GetAsync("user-a");
        await gateA.Entered.Task.WaitAsync(Timeout);
        var gateB = fixture.Loader.Hold();
        var loadB = fixture.Cache.GetAsync("user-b");
        await gateB.Entered.Task.WaitAsync(Timeout);

        fixture.Cache.InvalidateMany(["user-a"]);
        gateA.Release.SetResult();
        gateB.Release.SetResult();
        await loadA.WaitAsync(Timeout);
        await loadB.WaitAsync(Timeout);

        var fresh = await fixture.Cache.GetAsync("user-a");
        Assert.Equal(["/3/"], fresh.SpaceRootPaths);
        Assert.Equal(3, fixture.Loader.LoadCalls);

        var cachedB = await fixture.Cache.GetAsync("user-b");
        Assert.Equal(["/2/"], cachedB.SpaceRootPaths);
        Assert.Equal(3, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task InvalidateMany_DuringMissLoad_ListedUsersAreAllReloaded()
    {
        using var fixture = new CacheFixture();
        var gateA = fixture.Loader.Hold();
        var loadA = fixture.Cache.GetAsync("user-a");
        await gateA.Entered.Task.WaitAsync(Timeout);
        var gateB = fixture.Loader.Hold();
        var loadB = fixture.Cache.GetAsync("user-b");
        await gateB.Entered.Task.WaitAsync(Timeout);

        fixture.Cache.InvalidateMany(["user-a", "user-b", "user-a", " "]);
        gateA.Release.SetResult();
        gateB.Release.SetResult();
        await loadA.WaitAsync(Timeout);
        await loadB.WaitAsync(Timeout);

        Assert.Equal(["/3/"], (await fixture.Cache.GetAsync("user-a")).SpaceRootPaths);
        Assert.Equal(["/4/"], (await fixture.Cache.GetAsync("user-b")).SpaceRootPaths);
        Assert.Equal(4, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task InvalidateAll_DuringMissLoad_LateSetDoesNotCacheStaleValueForAnyUser()
    {
        using var fixture = new CacheFixture();
        var gateA = fixture.Loader.Hold();
        var loadA = fixture.Cache.GetAsync("user-a");
        await gateA.Entered.Task.WaitAsync(Timeout);
        var gateB = fixture.Loader.Hold();
        var loadB = fixture.Cache.GetAsync("user-b");
        await gateB.Entered.Task.WaitAsync(Timeout);

        fixture.Cache.InvalidateAll();
        gateA.Release.SetResult();
        gateB.Release.SetResult();
        await loadA.WaitAsync(Timeout);
        await loadB.WaitAsync(Timeout);

        Assert.Equal(["/3/"], (await fixture.Cache.GetAsync("user-a")).SpaceRootPaths);
        Assert.Equal(["/4/"], (await fixture.Cache.GetAsync("user-b")).SpaceRootPaths);
        Assert.Equal(4, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task InvalidateAll_AfterValueIsCached_ForcesReloadForAllUsers()
    {
        using var fixture = new CacheFixture();
        await fixture.Cache.GetAsync("user-a");
        await fixture.Cache.GetAsync("user-b");

        fixture.Cache.InvalidateAll();

        Assert.Equal(["/3/"], (await fixture.Cache.GetAsync("user-a")).SpaceRootPaths);
        Assert.Equal(["/4/"], (await fixture.Cache.GetAsync("user-b")).SpaceRootPaths);
        Assert.Equal(4, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task InvalidateAll_Consecutive_DuringMissLoadAndAfter_NeverCachesStaleAndCachesFreshLoad()
    {
        using var fixture = new CacheFixture();
        var gate = fixture.Loader.Hold();
        var staleLoad = fixture.Cache.GetAsync("user-a");
        await gate.Entered.Task.WaitAsync(Timeout);

        for (var i = 0; i < 5; i++)
            fixture.Cache.InvalidateAll();
        gate.Release.SetResult();
        await staleLoad.WaitAsync(Timeout);

        var fresh = await fixture.Cache.GetAsync("user-a");
        Assert.Equal(["/2/"], fresh.SpaceRootPaths);

        fixture.Cache.InvalidateAll();
        fixture.Cache.InvalidateAll();

        var afterSecondReset = await fixture.Cache.GetAsync("user-a");
        Assert.Equal(["/3/"], afterSecondReset.SpaceRootPaths);
        Assert.Equal(["/3/"], (await fixture.Cache.GetAsync("user-a")).SpaceRootPaths);
        Assert.Equal(3, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task InvalidateOtherUser_DuringMissLoad_DoesNotAffectLoadingUser()
    {
        using var fixture = new CacheFixture();
        var gate = fixture.Loader.Hold();
        var load = fixture.Cache.GetAsync("user-a");
        await gate.Entered.Task.WaitAsync(Timeout);

        fixture.Cache.Invalidate("user-b");
        fixture.Cache.InvalidateMany(["user-c"]);
        gate.Release.SetResult();
        await load.WaitAsync(Timeout);

        Assert.Equal(["/1/"], (await fixture.Cache.GetAsync("user-a")).SpaceRootPaths);
        Assert.Equal(1, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task Invalidate_ThenInvalidateAll_DuringMissLoad_StaleValueIsStillNotCached()
    {
        using var fixture = new CacheFixture();
        var gate = fixture.Loader.Hold();
        var load = fixture.Cache.GetAsync("user-a");
        await gate.Entered.Task.WaitAsync(Timeout);

        fixture.Cache.Invalidate("user-a");
        fixture.Cache.InvalidateAll();
        gate.Release.SetResult();
        await load.WaitAsync(Timeout);

        Assert.Equal(["/2/"], (await fixture.Cache.GetAsync("user-a")).SpaceRootPaths);
        Assert.Equal(["/2/"], (await fixture.Cache.GetAsync("user-a")).SpaceRootPaths);
        Assert.Equal(2, fixture.Loader.LoadCalls);
    }

    [Fact]
    public async Task Invalidate_BeforeLoadStarts_DoesNotPreventCachingOfNewLoad()
    {
        using var fixture = new CacheFixture();

        fixture.Cache.Invalidate("user-a");
        fixture.Cache.InvalidateAll();
        await fixture.Cache.GetAsync("user-a");
        await fixture.Cache.GetAsync("user-a");

        Assert.Equal(1, fixture.Loader.LoadCalls);
    }

    private sealed class Gate
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class LoaderInterceptor : IInterceptor
    {
        private const int AssignedSpaceId = 17;
        private readonly ConcurrentQueue<Gate> _holds = new();
        private int _loadCalls;

        public int LoadCalls => Volatile.Read(ref _loadCalls);

        public Gate Hold()
        {
            var gate = new Gate();
            _holds.Enqueue(gate);
            return gate;
        }

        public void Intercept(IInvocation invocation)
        {
            invocation.ReturnValue = invocation.Method.Name switch
            {
                "GetScopeAccountAsync" => Task.FromResult<UserScopeAccountDto?>(new UserScopeAccountDto(false)),
                "GetScopeIdsAsync" => Task.FromResult(new List<int> { AssignedSpaceId }),
                nameof(ISpaceScopeService.BuildAsync) => BuildAsync(
                    Assert.IsType<BuildTargetSpaceScopeInput>(invocation.Arguments[0])),
                _ => throw new NotSupportedException(invocation.Method.Name)
            };
        }

        private async Task<SpaceAccessScope> BuildAsync(BuildTargetSpaceScopeInput input)
        {
            Assert.False(input.TargetHasGlobalAccess);
            Assert.Equal(AssignedSpaceId, Assert.Single(input.TargetSpaceIds));
            var order = Interlocked.Increment(ref _loadCalls);
            if (_holds.TryDequeue(out var gate))
            {
                gate.Entered.TrySetResult();
                await gate.Release.Task;
            }

            return new SpaceAccessScope(false, [$"/{order}/"]);
        }
    }

    private sealed class CacheFixture : IDisposable
    {
        private readonly MemoryCache _memoryCache = new(new MemoryCacheOptions());
        private readonly ServiceProvider _provider;
        private readonly PermissionScopeCacheService _cache;

        public LoaderInterceptor Loader { get; } = new();
        public PermissionScopeCacheService Cache => _cache;

        public CacheFixture()
        {
            var generator = new ProxyGenerator();
            var services = new ServiceCollection();
            services.AddSingleton(generator.CreateInterfaceProxyWithoutTarget<IApplicationUserRepository>(Loader));
            services.AddSingleton(generator.CreateInterfaceProxyWithoutTarget<IUserPermissionScopeRepository>(Loader));
            services.AddSingleton(generator.CreateInterfaceProxyWithoutTarget<ISpaceScopeService>(Loader));
            _provider = services.BuildServiceProvider();
            _cache = new PermissionScopeCacheService(_memoryCache, _provider.GetRequiredService<IServiceScopeFactory>());
        }

        public void Dispose()
        {
            _provider.Dispose();
            _memoryCache.Dispose();
        }
    }
}
