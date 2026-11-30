using System.Security.Claims;
using KiraTakip.Authorization;
using KiraTakip.Models.Dtos;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Web.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace KiraTakip.Tests;

public class YetkiKapsamiActionFilterTests
{
    [Fact]
    public async Task OnActionExecution_AuthenticatedUser_InitializesOnceAndRunsAction()
    {
        var harness = new FilterHarness();

        var nextCalls = await harness.RunAsync(FilterHarness.User("user-a"));

        Assert.Equal(1, nextCalls);
        Assert.Equal("user-a", harness.Context.InitializedUserId);
        Assert.Equal(1, harness.Cache.GetCalls);
        Assert.Equal(1, harness.Initializer.InitializeCalls);
        Assert.False(harness.Context.GlobalAccess);
        Assert.Equal(["/1/"], harness.Context.SpaceScope.RootPaths);
    }

    [Fact]
    public async Task OnActionExecution_SameUserAgain_DoesNotInitializeOrLoadCacheSecondTime()
    {
        var harness = new FilterHarness();

        await harness.RunAsync(FilterHarness.User("user-a"));
        var nextCalls = await harness.RunAsync(FilterHarness.User("user-a"));

        Assert.Equal(1, nextCalls);
        Assert.Equal(1, harness.Cache.GetCalls);
        Assert.Equal(1, harness.Initializer.InitializeCalls);
        Assert.Equal("user-a", harness.Context.InitializedUserId);
    }

    [Fact]
    public async Task OnActionExecution_DifferentUserOnInitializedContext_ThrowsAndKeepsFirstScope()
    {
        var harness = new FilterHarness();
        await harness.RunAsync(FilterHarness.User("user-a"));

        var nextCalls = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            nextCalls = await harness.RunAsync(FilterHarness.User("user-b")));

        Assert.Equal(0, nextCalls);
        Assert.Equal("user-a", harness.Context.InitializedUserId);
        Assert.Equal(1, harness.Cache.GetCalls);
        Assert.False(harness.Context.GlobalAccess);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task OnActionExecution_MissingOrEmptyNameIdentifier_DoesNotInitializeAndGrantsNoGlobalAccess(string? userId)
    {
        var harness = new FilterHarness { Dto = new UserScopeDto { GlobalAccess = true } };
        var claims = new List<Claim> { new(ClaimTypes.Email, "a@example.com") };
        if (userId != null)
            claims.Add(new Claim(ClaimTypes.NameIdentifier, userId));

        var nextCalls = await harness.RunAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")));

        Assert.Equal(1, nextCalls);
        Assert.Null(harness.Context.InitializedUserId);
        Assert.Equal(0, harness.Cache.GetCalls);
        Assert.Equal(0, harness.Initializer.InitializeCalls);
        Assert.Throws<InvalidOperationException>(() => harness.Context.GlobalAccess);
        Assert.Throws<InvalidOperationException>(() => harness.Context.IsSpaceInScope("/1/"));
    }

    [Fact]
    public async Task OnActionExecution_UnauthenticatedUser_DoesNotInitialize()
    {
        var harness = new FilterHarness();
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-a")]));

        var nextCalls = await harness.RunAsync(anonymous);

        Assert.Equal(1, nextCalls);
        Assert.Null(harness.Context.InitializedUserId);
        Assert.Equal(0, harness.Cache.GetCalls);
    }

    [Fact]
    public async Task OnActionExecution_SameEmailAndTenantButDifferentNameIdentifier_IsNotTreatedAsSameUser()
    {
        var harness = new FilterHarness();
        await harness.RunAsync(FilterHarness.User("user-a", email: "same@example.com", tenantId: "7"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RunAsync(FilterHarness.User("user-b", email: "same@example.com", tenantId: "7")));

        Assert.Equal("user-a", harness.Context.InitializedUserId);
        Assert.Equal(1, harness.Cache.GetCalls);
    }

    [Fact]
    public async Task OnActionExecution_NameIdentifierComparisonIsCaseSensitive()
    {
        var harness = new FilterHarness();
        await harness.RunAsync(FilterHarness.User("User-A"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RunAsync(FilterHarness.User("user-a")));

        Assert.Equal("User-A", harness.Context.InitializedUserId);
    }

    [Fact]
    public async Task OnActionExecution_SkipPermissionScope_SkipsInitializationButStillRunsAction()
    {
        var harness = new FilterHarness();

        var nextCalls = await harness.RunAsync(FilterHarness.User("user-a"), skipPermissionScope: true);

        Assert.Equal(1, nextCalls);
        Assert.Null(harness.Context.InitializedUserId);
        Assert.Equal(0, harness.Cache.GetCalls);
        Assert.Equal(0, harness.Initializer.InitializeCalls);
        Assert.Throws<InvalidOperationException>(() => harness.Context.GlobalAccess);
    }

    [Fact]
    public async Task OnActionExecution_SkipPermissionScope_DoesNotThrowForDifferentInitializedUser()
    {
        var harness = new FilterHarness();
        await harness.RunAsync(FilterHarness.User("user-a"));

        var nextCalls = await harness.RunAsync(FilterHarness.User("user-b"), skipPermissionScope: true);

        Assert.Equal(1, nextCalls);
        Assert.Equal("user-a", harness.Context.InitializedUserId);
        Assert.Equal(1, harness.Cache.GetCalls);
    }

    [Fact]
    public async Task OnActionExecution_CacheLoadFails_DoesNotInitializeAndDoesNotRunAction()
    {
        var harness = new FilterHarness { CacheFailure = new InvalidOperationException("cache yuklenemedi") };

        var nextCalls = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            nextCalls = await harness.RunAsync(FilterHarness.User("user-a")));

        Assert.Equal(0, nextCalls);
        Assert.Null(harness.Context.InitializedUserId);
        Assert.Equal(1, harness.Cache.GetCalls);
        Assert.Throws<InvalidOperationException>(() => harness.Context.GlobalAccess);
    }

    private sealed class FilterHarness
    {
        public PermissionScopeContext Context { get; } = TestScopes.Uninitialized();
        public UserScopeDto Dto { get; set; } = new() { GlobalAccess = false, SpaceRootPaths = ["/1/"] };
        public Exception? CacheFailure { get; set; }
        public CountingCache Cache { get; }
        public CountingInitializer Initializer { get; }

        public FilterHarness()
        {
            Cache = new CountingCache(this);
            Initializer = new CountingInitializer(Context);
        }

        public static ClaimsPrincipal User(string userId, string? email = null, string? tenantId = null)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
            if (email != null)
                claims.Add(new Claim(ClaimTypes.Email, email));
            if (tenantId != null)
                claims.Add(new Claim(AppClaimTypes.TenantId, tenantId));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
        }

        public async Task<int> RunAsync(ClaimsPrincipal user, bool skipPermissionScope = false)
        {
            var httpContext = new DefaultHttpContext { User = user };
            var descriptor = new ActionDescriptor
            {
                EndpointMetadata = skipPermissionScope ? [new SkipPermissionScopeAttribute()] : []
            };
            var actionContext = new ActionContext(httpContext, new RouteData(), descriptor);
            var filters = new List<IFilterMetadata>();
            var executing = new ActionExecutingContext(
                actionContext, filters, new Dictionary<string, object?>(), new object());

            var nextCalls = 0;
            await new YetkiKapsamiActionFilter(Cache, Initializer).OnActionExecutionAsync(executing, () =>
            {
                nextCalls++;
                return Task.FromResult(new ActionExecutedContext(actionContext, filters, new object()));
            });
            return nextCalls;
        }
    }

    private sealed class CountingCache(FilterHarness harness) : IPermissionScopeCache
    {
        public int GetCalls { get; private set; }

        public Task<UserScopeDto> GetAsync(string userId)
        {
            GetCalls++;
            return harness.CacheFailure != null
                ? Task.FromException<UserScopeDto>(harness.CacheFailure)
                : Task.FromResult(harness.Dto);
        }

        public void Invalidate(string userId) { }
        public void InvalidateMany(IEnumerable<string> userIds) { }
        public void InvalidateAll() { }
    }

    private sealed class CountingInitializer(PermissionScopeContext inner) : IPermissionScopeInitializer
    {
        public int InitializeCalls { get; private set; }

        public string? InitializedUserId => inner.InitializedUserId;

        public void InitializeUser(string userId, UserScopeDto dto)
        {
            InitializeCalls++;
            inner.InitializeUser(userId, dto);
        }
    }
}
