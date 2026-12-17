using KiraTakip.Services.Interfaces.Identity;

namespace KiraTakip.Web.Authorization;

public class CurrentUserPermissions(ICurrentUserPermissionService permissionService) : ICurrentUserPermissions
{
    public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
        => permissionService.HasPermissionAsync(permission, cancellationToken);
}
