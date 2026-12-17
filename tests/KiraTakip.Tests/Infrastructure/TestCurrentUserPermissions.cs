using KiraTakip.Services.Interfaces.Identity;

namespace KiraTakip.Tests;

internal sealed class TestCurrentUserPermissions(params string[] permissions) : ICurrentUserPermissions
{
    public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
        => Task.FromResult(permissions.Contains(permission));
}
