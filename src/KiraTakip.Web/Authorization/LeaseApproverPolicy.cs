using KiraTakip.Authorization;
using KiraTakip.Services.Interfaces.Leases;

namespace KiraTakip.Web.Authorization;

public class LeaseApproverPolicy(ICurrentUserPermissionService permissionService) : ILeaseApproverPolicy
{
    public Task<bool> CanApproveLeaseAsync(CancellationToken cancellationToken = default)
        => permissionService.HasPermissionAsync(PermissionCatalog.Lease.Approve, cancellationToken);

    public Task<bool> CanApproveGroupAsync(CancellationToken cancellationToken = default)
        => permissionService.HasPermissionAsync(PermissionCatalog.Lease.ApproveGroup, cancellationToken);

    public Task<bool> CanEditBilledAreaAsync(CancellationToken cancellationToken = default)
        => permissionService.HasPermissionAsync(PermissionCatalog.Lease.EditBilledArea, cancellationToken);
}
