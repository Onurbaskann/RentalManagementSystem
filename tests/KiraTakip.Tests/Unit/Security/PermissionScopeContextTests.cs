using KiraTakip.Models.Dtos;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Tenants;

namespace KiraTakip.Tests;

public class PermissionScopeContextTests
{
    [Fact]
    public void Read_BeforeInitialization_ThrowsInvalidOperation()
    {
        var context = TestScopes.Uninitialized();

        Assert.Null(context.InitializedUserId);
        Assert.Throws<InvalidOperationException>(() => context.GlobalAccess);
        Assert.Throws<InvalidOperationException>(() => context.SpaceScope);
        Assert.Throws<InvalidOperationException>(() => context.IsSpaceInScope("/1/"));
    }

    [Fact]
    public void InitializeUser_SecondCallWithSameUser_ThrowsAndKeepsFirstScope()
    {
        var context = TestScopes.ForUser("user-a", "/1/");

        Assert.Throws<InvalidOperationException>(() =>
            context.InitializeUser("user-a", new UserScopeDto { GlobalAccess = true }));

        Assert.Equal("user-a", context.InitializedUserId);
        Assert.False(context.GlobalAccess);
        Assert.True(context.IsSpaceInScope("/1/2/"));
    }

    [Fact]
    public void InitializeUser_SecondCallWithDifferentUser_ThrowsAndKeepsFirstScope()
    {
        var context = TestScopes.ForUser("user-a", "/1/");

        Assert.Throws<InvalidOperationException>(() =>
            context.InitializeUser("user-b", new UserScopeDto { GlobalAccess = true }));

        Assert.Equal("user-a", context.InitializedUserId);
        Assert.False(context.GlobalAccess);
        Assert.False(context.IsSpaceInScope("/2/"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void InitializeUser_BlankUserId_ThrowsAndDoesNotInitialize(string userId)
    {
        var context = TestScopes.Uninitialized();

        Assert.Throws<ArgumentException>(() =>
            context.InitializeUser(userId, new UserScopeDto { GlobalAccess = true }));

        Assert.Null(context.InitializedUserId);
        Assert.Throws<InvalidOperationException>(() => context.GlobalAccess);
    }

    [Fact]
    public void InitializeUser_NullUserIdOrDto_ThrowsAndDoesNotInitialize()
    {
        var context = TestScopes.Uninitialized();

        Assert.ThrowsAny<ArgumentException>(() => context.InitializeUser(null!, new UserScopeDto()));
        Assert.Throws<ArgumentNullException>(() => context.InitializeUser("user-a", null!));

        Assert.Null(context.InitializedUserId);
    }

    [Fact]
    public void InitializeUser_NarrowScope_IsNotGlobalAndRespectsNumericPrefix()
    {
        var context = TestScopes.ForUser("user-a", "/5/");

        Assert.False(context.GlobalAccess);
        Assert.True(context.IsSpaceInScope("/5/"));
        Assert.True(context.IsSpaceInScope("/5/7/"));
        Assert.False(context.IsSpaceInScope("/50/"));
    }

    [Fact]
    public void ServiceEntry_WithUninitializedReader_FailsClosedBeforeTouchingRepository()
    {
        var service = new TenantService(
            null!, null!, null!, null!, null!, TestScopes.Uninitialized(), null!, null!, TestBusinessClock.Create());

        Assert.Throws<InvalidOperationException>(() => service.CanCreate());
        Assert.Throws<InvalidOperationException>(() => { _ = service.GetAllAsync(); });
    }

    [Fact]
    public void AreAllSpacesInScope_RequiresEveryPath_AndEmptyListIsOnlyForGlobal()
    {
        var scoped = TestScopes.For("/1/", "/5/");

        Assert.True(scoped.AreAllSpacesInScope(["/1/2/", "/5/"]));
        Assert.False(scoped.AreAllSpacesInScope(["/1/2/", "/9/"]));
        Assert.False(scoped.AreAllSpacesInScope(["/50/"]));
        Assert.False(scoped.AreAllSpacesInScope([]));
        Assert.True(TestScopes.Global().AreAllSpacesInScope([]));
        Assert.True(TestScopes.Global().AreAllSpacesInScope(["/9/"]));
        Assert.Throws<InvalidOperationException>(() => TestScopes.Uninitialized().AreAllSpacesInScope(["/1/"]));
    }
}
