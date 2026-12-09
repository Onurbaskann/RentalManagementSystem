using KiraTakip.Data;
using KiraTakip.Models.Dtos.Lease;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

// Onay planında KIRA dışı ilgisiz eksik tarifeler için "kesilmeyecek" kararı üretir; seed borç tiplerine dokunmaz.
internal static class ApprovalDecisions
{
    public static async Task<IReadOnlyList<LeaseRateFreezeDecision>> ForLeaseAsync(
        ApplicationDbContext context,
        int leaseId,
        IReadOnlyList<LeaseRateFreezeDecision>? explicitDecisions = null)
    {
        var start = await context.Leases.AsNoTracking()
            .Where(lease => lease.Id == leaseId)
            .Select(lease => lease.StartDate)
            .SingleAsync();
        var plan = await new LeaseServiceTestHarness(context).CreateFreezeService().BuildPlanByIdAsync(
            new BuildLeaseRateFreezePlanByIdInput(
                leaseId, new DateTime(start.Year, start.Month, 1), TestBusinessClock.Create().Today.Year));
        var given = explicitDecisions ?? [];
        var givenKeys = given.Select(d => (d.LeaseAreaId, d.ChargeTypeId)).ToHashSet();
        return given
            .Concat(plan.MissingLines
                .Where(line => !line.BlocksApproval && !givenKeys.Contains((line.LeaseAreaId, line.ChargeTypeId)))
                .Select(line => new LeaseRateFreezeDecision(line.LeaseAreaId, line.ChargeTypeId, true)))
            .ToList();
    }

    public static async Task<IReadOnlyDictionary<int, IReadOnlyList<LeaseRateFreezeDecision>>> ForGroupAsync(
        ApplicationDbContext context,
        int groupId)
    {
        var leaseIds = await context.Leases.AsNoTracking()
            .Where(lease => lease.LeaseGroupId == groupId)
            .Select(lease => lease.Id)
            .ToListAsync();
        var result = new Dictionary<int, IReadOnlyList<LeaseRateFreezeDecision>>();
        foreach (var id in leaseIds)
            result[id] = await ForLeaseAsync(context, id);
        return result;
    }
}
