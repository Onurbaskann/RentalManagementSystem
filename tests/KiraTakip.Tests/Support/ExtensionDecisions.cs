using KiraTakip.Data;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

// Uzatma/yeniden üretim önizlemesinde ağaçta tarifesi bulunamayan satırlar için açık karar üretir:
// KIRA için önceki özel fiyat (yoksa 1000), diğerleri için "kesilmeyecek". Seed borç tiplerine dokunmaz.
internal static class ExtensionDecisions
{
    public static async Task<IReadOnlyList<LeaseRateFreezeDecision>> ForLeaseAsync(
        ApplicationDbContext context,
        int leaseId,
        DateTime newEndDate,
        IReadOnlyCollection<int>? coveredChargeTypeIds = null,
        IReadOnlyList<LeaseRateFreezeDecision>? explicitDecisions = null,
        bool anchoredMonthly = false)
    {
        var lease = await LoadAsync(context, leaseId);
        var preview = await new LeaseServiceTestHarness(context) { AnchoredMonthly = anchoredMonthly }.CreateFreezeService()
            .GetExtensionPreviewAsync(new GetLeaseRateExtensionPreviewInput(lease, newEndDate));
        return Complete(preview.Lines, coveredChargeTypeIds, explicitDecisions);
    }

    public static async Task<IReadOnlyDictionary<int, IReadOnlyList<LeaseRateFreezeDecision>>> ForGroupAsync(
        ApplicationDbContext context,
        int groupId,
        DateTime newEndDate)
    {
        var leaseIds = await context.Leases.AsNoTracking()
            .Where(item => item.LeaseGroupId == groupId)
            .Select(item => item.Id)
            .ToListAsync();
        var result = new Dictionary<int, IReadOnlyList<LeaseRateFreezeDecision>>();
        foreach (var leaseId in leaseIds)
            result[leaseId] = await ForLeaseAsync(context, leaseId, newEndDate);
        return result;
    }

    public static async Task<IReadOnlyList<LeaseRateFreezeDecision>> ForRegenerationAsync(
        ApplicationDbContext context,
        int leaseId,
        DateTime startMonth,
        IReadOnlyCollection<int>? coveredChargeTypeIds = null,
        IReadOnlyList<LeaseRateFreezeDecision>? explicitDecisions = null,
        bool anchoredMonthly = false)
    {
        var lease = await LoadAsync(context, leaseId);
        var lines = await new LeaseServiceTestHarness(context) { AnchoredMonthly = anchoredMonthly }.CreateFreezeService()
            .GetRegenerationRatesAsync(new GetLeaseRegenerationRatesInput(lease, startMonth));
        return Complete(lines, coveredChargeTypeIds, explicitDecisions);
    }

    private static Task<Lease> LoadAsync(ApplicationDbContext context, int leaseId)
        => context.Leases.AsNoTracking()
            .Include(item => item.Areas)
            .SingleAsync(item => item.Id == leaseId);

    private static IReadOnlyList<LeaseRateFreezeDecision> Complete(
        IReadOnlyList<LeaseExtensionRateLineDto> lines,
        IReadOnlyCollection<int>? coveredChargeTypeIds,
        IReadOnlyList<LeaseRateFreezeDecision>? explicitDecisions)
    {
        var given = explicitDecisions ?? [];
        var givenKeys = given.Select(d => (d.LeaseAreaId, d.ChargeTypeId)).ToHashSet();
        var covered = coveredChargeTypeIds ?? [];
        return given
            .Concat(lines
                .Where(line => line.NeedsDecision
                    && !covered.Contains(line.Current.ChargeTypeId)
                    && !givenKeys.Contains((line.Current.LeaseAreaId, line.Current.ChargeTypeId)))
                .Select(line => line.Current.BlocksApproval
                    ? new LeaseRateFreezeDecision(
                        line.Current.LeaseAreaId, line.Current.ChargeTypeId, false,
                        line.OldMethod ?? CalculationMethod.Fixed, line.OldUnitValue ?? 1000m, line.OldKdvRate ?? 0m)
                    : new LeaseRateFreezeDecision(line.Current.LeaseAreaId, line.Current.ChargeTypeId, true)))
            .ToList();
    }
}
