using KiraTakip.Authorization;
using KiraTakip.Tests.Integration.SecurityAccess;
using KiraTakip.Web.Authorization;

namespace KiraTakip.Tests.Unit.Leases;

public class LeaseApproverPolicyTests
{
    [Fact]
    public async Task Policy_ReadsCurrentUserPermissions_ForLeaseAndGroupApproval()
    {
        var leaseApprover = new LeaseApproverPolicy(new AccessPermissionService(PermissionCatalog.Lease.Approve));
        var groupApprover = new LeaseApproverPolicy(new AccessPermissionService(PermissionCatalog.Lease.ApproveGroup));
        var none = new LeaseApproverPolicy(new AccessPermissionService(PermissionCatalog.Lease.UpdateDraft));

        Assert.True(await leaseApprover.CanApproveLeaseAsync());
        Assert.False(await leaseApprover.CanApproveGroupAsync());
        Assert.True(await groupApprover.CanApproveGroupAsync());
        Assert.False(await groupApprover.CanApproveLeaseAsync());
        Assert.False(await none.CanApproveLeaseAsync());
        Assert.False(await none.CanApproveGroupAsync());
    }
}
