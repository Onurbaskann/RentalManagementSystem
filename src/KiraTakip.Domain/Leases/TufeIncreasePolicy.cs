using KiraTakip.Domain.Charges;

namespace KiraTakip.Domain.Leases;

public static class TufeIncreasePolicy
{
    public static DateTime NextAnniversary(DateTime leaseStartDate, int appliedIncreaseCount)
        => leaseStartDate.Date.AddYears(appliedIncreaseCount + 1);

    public static bool IsPending(
        DateTime leaseStartDate, DateTime leaseEndDate, int appliedIncreaseCount, DateTime today, int periodMonths)
    {
        var anniversary = NextAnniversary(leaseStartDate, appliedIncreaseCount);
        return anniversary <= today.Date
            && anniversary <= leaseEndDate.Date
            && RegenerationStart(anniversary, leaseStartDate, periodMonths) <= leaseEndDate.Date;
    }

    public static (int Year, int Month) ReferenceMonth(DateTime anniversary)
    {
        var reference = anniversary.AddMonths(-1);
        return (reference.Year, reference.Month);
    }

    public static decimal Apply(decimal previousAmount, decimal ratePercent)
        => Math.Round(previousAmount * (1 + ratePercent / 100m), 2, MidpointRounding.AwayFromZero);

    public static DateTime EffectiveFrom(DateTime anniversary, DateTime leaseStartDate, int periodMonths)
        => LeaseRateSelectionPolicy.EffectiveMonthForExtension(anniversary, periodMonths, leaseStartDate);

    public static DateTime RegenerationStart(DateTime anniversary, DateTime leaseStartDate, int periodMonths)
        => periodMonths <= 1
            ? EffectiveFrom(anniversary, leaseStartDate, periodMonths)
            : BillingPeriodPolicy.GetContainingPeriodStart(leaseStartDate, periodMonths, anniversary);
}
