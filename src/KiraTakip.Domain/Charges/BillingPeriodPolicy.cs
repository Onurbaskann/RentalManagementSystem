using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Charges;

public static class BillingPeriodPolicy
{
    // Aylık tarifeyi dönem tutarına çevirir: yalnız Aylık Sabit kalem dönemdeki ay sayısıyla çarpılır.
    public static decimal ToPeriodUnitValue(decimal monthlyUnitValue, ChargeTypeBehavior behavior, BillingPeriod period)
        => behavior == ChargeTypeBehavior.MonthlyFixed ? monthlyUnitValue * (int)period : monthlyUnitValue;

    // Bir dönemin tutarını başka dönemin tutarına çevirir (ör. taslakta 3 aylıktan yıllığa geçiş); yalnız Aylık Sabit kalem.
    public static decimal ConvertPeriodUnitValue(decimal unitValue, ChargeTypeBehavior behavior, BillingPeriod from, BillingPeriod to)
        => behavior != ChargeTypeBehavior.MonthlyFixed || from == to
            ? unitValue
            : Math.Round(unitValue * (int)to / (int)from, 2, MidpointRounding.AwayFromZero);

    public static DateTime GetPeriodStart(DateTime anchorStartDate, int periodMonths, int index)
        => anchorStartDate.Date.AddMonths(index * periodMonths);

    public static IEnumerable<DateTime> GetPeriodStarts(
        DateTime leaseStartDate,
        DateTime leaseEndDate,
        int periodMonths)
    {
        var anchor = leaseStartDate.Date;
        for (var k = 0; ; k++)
        {
            var start = GetPeriodStart(anchor, periodMonths, k);
            if (start > leaseEndDate.Date)
                yield break;
            yield return start;
        }
    }

    public static DateTime GetPeriodEnd(DateTime anchorStartDate, int periodMonths, int index)
        => GetPeriodStart(anchorStartDate, periodMonths, index + 1).AddDays(-1);

    public static int GetPeriodIndex(DateTime anchorStartDate, int periodMonths, DateTime date)
    {
        var anchor = anchorStartDate.Date;
        var day = date.Date;
        if (day < anchor)
            throw new ArgumentOutOfRangeException(nameof(date), "Tarih çapadan önce olamaz.");

        var index = ((day.Year - anchor.Year) * 12 + day.Month - anchor.Month) / periodMonths;
        while (GetPeriodStart(anchor, periodMonths, index) > day)
            index--;
        while (GetPeriodStart(anchor, periodMonths, index + 1) <= day)
            index++;
        return index;
    }

    public static DateTime GetContainingPeriodStart(DateTime anchorStartDate, int periodMonths, DateTime date)
        => GetPeriodStart(anchorStartDate, periodMonths, GetPeriodIndex(anchorStartDate, periodMonths, date));

    public static DateTime GetContainingPeriodEnd(DateTime anchorStartDate, int periodMonths, DateTime date)
        => GetPeriodEnd(anchorStartDate, periodMonths, GetPeriodIndex(anchorStartDate, periodMonths, date));

    public static int GetPeriodDayCount(DateTime anchorStartDate, int periodMonths, int index)
        => (GetPeriodEnd(anchorStartDate, periodMonths, index).Date
            - GetPeriodStart(anchorStartDate, periodMonths, index).Date).Days + 1;

    public static decimal CalculatePeriodMultiplier(
        DateTime periodStartDate,
        DateTime leaseStartDate,
        DateTime leaseEndDate,
        int periodMonths)
    {
        var index = GetPeriodIndex(leaseStartDate, periodMonths, periodStartDate);
        var start = GetPeriodStart(leaseStartDate, periodMonths, index);
        var end = GetPeriodEnd(leaseStartDate, periodMonths, index);
        var activeStart = leaseStartDate.Date > start ? leaseStartDate.Date : start;
        var activeEnd = leaseEndDate.Date < end ? leaseEndDate.Date : end;

        if (activeStart == start && activeEnd == end)
            return 1m;

        var activeDays = (activeEnd - activeStart).Days + 1;
        var periodDays = (end - start).Days + 1;
        return Math.Min(1m, (decimal)activeDays / periodDays);
    }

    public static decimal Prorate(
        decimal amount,
        DateTime periodStartDate,
        DateTime leaseStartDate,
        DateTime leaseEndDate,
        int periodMonths)
    {
        var index = GetPeriodIndex(leaseStartDate, periodMonths, periodStartDate);
        var start = GetPeriodStart(leaseStartDate, periodMonths, index);
        var end = GetPeriodEnd(leaseStartDate, periodMonths, index);
        var activeStart = leaseStartDate.Date > start ? leaseStartDate.Date : start;
        var activeEnd = leaseEndDate.Date < end ? leaseEndDate.Date : end;

        if (activeStart == start && activeEnd == end)
            return Math.Round(amount, 2);

        var activeDays = (activeEnd - activeStart).Days + 1;
        var periodDays = (end - start).Days + 1;
        return Math.Round(amount * activeDays / periodDays, 2);
    }
}
