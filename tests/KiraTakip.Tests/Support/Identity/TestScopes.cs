using KiraTakip.Models.Dtos;
using KiraTakip.Services.Identity;

namespace KiraTakip.Tests;

internal static class TestScopes
{
    public static PermissionScopeContext Global(string userId = "test-user")
        => Initialized(userId, new UserScopeDto { GlobalAccess = true });

    public static PermissionScopeContext For(params string[] rootPaths)
        => ForUser("test-user", rootPaths);

    public static PermissionScopeContext ForUser(string userId, params string[] rootPaths)
        => Initialized(userId, new UserScopeDto { GlobalAccess = false, SpaceRootPaths = rootPaths });

    public static PermissionScopeContext Uninitialized() => new();

    private static PermissionScopeContext Initialized(string userId, UserScopeDto dto)
    {
        var context = new PermissionScopeContext();
        context.InitializeUser(userId, dto);
        return context;
    }
}
