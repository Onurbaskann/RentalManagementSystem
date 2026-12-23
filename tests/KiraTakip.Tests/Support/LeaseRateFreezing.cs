using KiraTakip.Data;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

// Sözleşmenin tarifesini başlangıç ayı ve başlangıç yılıyla dondurur. Eksik KIRA'ya 1000 sabit fiyat, diğer eksiklere "kesilmeyecek" kararı verir.
internal static class LeaseRateFreezing
{
    public static async Task FreezeAsync(
        ApplicationDbContext context,
        int leaseId,
        IReadOnlyList<LeaseRateFreezeDecision>? explicitDecisions = null,
        bool anchoredMonthly = false)
    {
        var start = await context.Leases.AsNoTracking()
            .Where(lease => lease.Id == leaseId)
            .Select(lease => lease.StartDate)
            .SingleAsync();
        var service = new LeaseServiceTestHarness(context) { AnchoredMonthly = anchoredMonthly }.CreateFreezeService();
        var plan = await service.BuildPlanByIdAsync(new BuildLeaseRateFreezePlanByIdInput(leaseId, new DateTime(start.Year, start.Month, 1), start.Year));
        var given = explicitDecisions ?? [];
        var givenKeys = given.Select(d => (d.LeaseAreaId, d.ChargeTypeId)).ToHashSet();
        var decisions = given
            .Concat(plan.MissingLines
                .Where(line => !givenKeys.Contains((line.LeaseAreaId, line.ChargeTypeId)))
                .Select(line => line.BlocksApproval
                    ? new LeaseRateFreezeDecision(line.LeaseAreaId, line.ChargeTypeId, false, CalculationMethod.Fixed, 1000m, 0m)
                    : new LeaseRateFreezeDecision(line.LeaseAreaId, line.ChargeTypeId, true)))
            .ToList();
        await service.ApplyAsync(new LeaseRateFreezePlanDecisionsInput(plan, decisions));
        await context.SaveChangesAsync();
    }
}
