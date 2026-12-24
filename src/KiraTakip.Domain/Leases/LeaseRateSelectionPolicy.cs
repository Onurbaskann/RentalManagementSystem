using KiraTakip.Domain.Charges;
using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Leases;

public sealed record LeaseRateRow(
    int Id,
    int LeaseAreaId,
    int ChargeTypeId,
    DateTime EffectiveFrom,
    LeaseRateSource Source);

public enum LeaseRateSelectionKind
{
    Selected = 1,
    NotCharged = 2,
    NotThisMonth = 3,
    OutOfScope = 4
}

public sealed record LeaseRateSelection(LeaseRateSelectionKind Kind, LeaseRateRow? Row);

public sealed record RateKey(int LeaseAreaId, int ChargeTypeId);

public sealed record RegenerationWindow(
    int LeaseAreaId,
    int ChargeTypeId,
    DateTime From,
    DateTime? UntilExclusive,
    int? ExistingRowIdAtFrom);

public static class LeaseRateSelectionPolicy
{
    public static LeaseRateSelection SelectForMonth(
        IEnumerable<LeaseRateRow> rows,
        int leaseAreaId,
        int chargeTypeId,
        DateTime monthStart,
        ChargeTypeBehavior behavior,
        DateTime leaseStartDate,
        BillingSchedule schedule)
    {
        var comparisonMonth = ToComparisonMonth(monthStart, schedule, nameof(monthStart));

        var keyRows = rows
            .Where(r => r.LeaseAreaId == leaseAreaId && r.ChargeTypeId == chargeTypeId)
            .ToList();

        if (keyRows.GroupBy(r => r.EffectiveFrom).Any(g => g.Count() > 1))
        {
            throw new InvalidOperationException(
                "Aynı alan, borç tipi ve başlangıç ayı için birden fazla fiyat satırı var.");
        }

        var selected = keyRows
            .Where(r => r.EffectiveFrom <= comparisonMonth)
            .OrderByDescending(r => r.EffectiveFrom)
            .FirstOrDefault();

        if (selected is null)
        {
            return new LeaseRateSelection(LeaseRateSelectionKind.OutOfScope, null);
        }

        if (selected.Source == LeaseRateSource.NotCharged)
        {
            return new LeaseRateSelection(LeaseRateSelectionKind.NotCharged, selected);
        }

        if (behavior == ChargeTypeBehavior.FirstMonthOneTime
            && (monthStart.Year != leaseStartDate.Year || monthStart.Month != leaseStartDate.Month))
        {
            return new LeaseRateSelection(LeaseRateSelectionKind.NotThisMonth, selected);
        }

        return new LeaseRateSelection(LeaseRateSelectionKind.Selected, selected);
    }

    public static DateTime EffectiveMonthForExtension(
        DateTime extensionStart, BillingSchedule schedule, DateTime? anchorStartDate = null)
    {
        var periodStart = ExtensionPeriodStart(extensionStart, schedule, anchorStartDate);
        return new DateTime(periodStart.Year, periodStart.Month, 1);
    }

    public static DateTime ExtensionPeriodStart(
        DateTime extensionStart, BillingSchedule schedule, DateTime? anchorStartDate = null)
    {
        if (!schedule.IsCalendarMonthly)
        {
            var anchor = anchorStartDate
                ?? throw new ArgumentNullException(nameof(anchorStartDate), "Dönemli sözleşmede çapa gerekir.");
            var index = BillingPeriodPolicy.GetPeriodIndex(anchor, schedule.Months, extensionStart);
            var periodStart = BillingPeriodPolicy.GetPeriodStart(anchor, schedule.Months, index);
            if (periodStart != extensionStart.Date)
            {
                periodStart = BillingPeriodPolicy.GetPeriodStart(anchor, schedule.Months, index + 1);
            }

            return periodStart;
        }

        return extensionStart.Day == 1
            ? extensionStart.Date
            : new DateTime(extensionStart.Year, extensionStart.Month, 1).AddMonths(1);
    }

    public static IReadOnlyList<RegenerationWindow> RegenerationWindows(
        DateTime selectedMonth,
        IEnumerable<RateKey> keys,
        IEnumerable<LeaseRateRow> existingRows,
        BillingSchedule schedule)
    {
        var comparisonMonth = ToComparisonMonth(selectedMonth, schedule, nameof(selectedMonth));

        var rowList = existingRows.ToList();

        return keys
            .Distinct()
            .OrderBy(k => k.LeaseAreaId)
            .ThenBy(k => k.ChargeTypeId)
            .Select(key =>
            {
                var keyRows = rowList
                    .Where(r => r.LeaseAreaId == key.LeaseAreaId && r.ChargeTypeId == key.ChargeTypeId)
                    .ToList();

                DateTime? until = keyRows
                    .Where(r => r.EffectiveFrom > comparisonMonth)
                    .OrderBy(r => r.EffectiveFrom)
                    .Select(r => (DateTime?)r.EffectiveFrom)
                    .FirstOrDefault();

                int? existingId = keyRows
                    .Where(r => r.EffectiveFrom == comparisonMonth)
                    .Select(r => (int?)r.Id)
                    .FirstOrDefault();

                return new RegenerationWindow(
                    key.LeaseAreaId, key.ChargeTypeId, selectedMonth, until, existingId);
            })
            .ToList();
    }

    private static DateTime ToComparisonMonth(DateTime value, BillingSchedule schedule, string paramName)
    {
        if (!schedule.IsCalendarMonthly)
        {
            return new DateTime(value.Year, value.Month, 1);
        }

        EnsureMonthStart(value, paramName);
        return value;
    }

    private static void EnsureMonthStart(DateTime value, string paramName)
    {
        if (value.Day != 1 || value.TimeOfDay != TimeSpan.Zero)
        {
            throw new ArgumentException("Tarih ayın 1'i ve saat 00:00 olmalıdır.", paramName);
        }
    }
}
