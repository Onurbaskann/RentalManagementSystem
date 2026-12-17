namespace KiraTakip.Domain.Charges;

public static class ChargePeriodPolicy
{
    public static IEnumerable<DateTime> GetMonthlyPeriodStarts(
        DateTime leaseStartDate,
        DateTime leaseEndDate)
    {
        var periodStart = new DateTime(leaseStartDate.Year, leaseStartDate.Month, 1);
        var lastPeriodStart = new DateTime(leaseEndDate.Year, leaseEndDate.Month, 1);

        while (periodStart <= lastPeriodStart)
        {
            yield return periodStart;
            periodStart = periodStart.AddMonths(1);
        }
    }

    public static DateTime GetPeriodEnd(DateTime periodStartDate, DateTime leaseEndDate)
    {
        var monthEnd = periodStartDate.AddMonths(1).AddDays(-1);
        return leaseEndDate < monthEnd ? leaseEndDate : monthEnd;
    }

    public static IEnumerable<DateTime> GetPeriodStarts(
        DateTime leaseStartDate,
        DateTime leaseEndDate,
        int periodMonths)
        => periodMonths <= 1
            ? GetMonthlyPeriodStarts(leaseStartDate, leaseEndDate)
            : BillingPeriodPolicy.GetPeriodStarts(leaseStartDate, leaseEndDate, periodMonths);

    public static DateTime GetPeriodEnd(
        DateTime periodStartDate,
        DateTime leaseStartDate,
        DateTime leaseEndDate,
        int periodMonths)
    {
        if (periodMonths <= 1)
            return GetPeriodEnd(periodStartDate, leaseEndDate);

        var periodEnd = BillingPeriodPolicy.GetContainingPeriodEnd(leaseStartDate, periodMonths, periodStartDate);
        return leaseEndDate < periodEnd ? leaseEndDate : periodEnd;
    }
}
