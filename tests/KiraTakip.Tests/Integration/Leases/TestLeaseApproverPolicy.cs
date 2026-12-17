using KiraTakip.Authorization;
using KiraTakip.Services.Interfaces.Leases;

namespace KiraTakip.Tests;

internal sealed class TestLeaseApproverPolicy(IReadOnlyCollection<string> permissions) : ILeaseApproverPolicy
{
    public Task<bool> CanApproveLeaseAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(permissions.Contains(PermissionCatalog.Lease.Approve));

    public Task<bool> CanApproveGroupAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(permissions.Contains(PermissionCatalog.Lease.ApproveGroup));

    public Task<bool> CanEditBilledAreaAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(permissions.Contains(PermissionCatalog.Lease.EditBilledArea));
}
