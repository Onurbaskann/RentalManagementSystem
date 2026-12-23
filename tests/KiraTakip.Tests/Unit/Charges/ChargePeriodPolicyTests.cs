using KiraTakip.Domain.Charges;

namespace KiraTakip.Tests;

public class ChargePeriodPolicyTests
{
    [Fact]
    public void GetMonthlyPeriodStarts_ShouldIncludeEveryLeaseMonth()
    {
        var result = ChargePeriodPolicy.GetMonthlyPeriodStarts(
            new DateTime(2026, 1, 20),
            new DateTime(2026, 3, 5)).ToList();

        Assert.Equal(
            [
                new DateTime(2026, 1, 1),
                new DateTime(2026, 2, 1),
                new DateTime(2026, 3, 1)
            ],
            result);
    }

    [Fact]
    public void GetPeriodEnd_ShouldUseLeaseEndForFinalPartialMonth()
    {
        var result = ChargePeriodPolicy.GetPeriodEnd(
            new DateTime(2026, 3, 1),
            new DateTime(2026, 3, 5));

        Assert.Equal(new DateTime(2026, 3, 5), result);
    }

    [Fact]
    public void GetPeriodEnd_ShouldUseMonthEndForEarlierPeriod()
    {
        var result = ChargePeriodPolicy.GetPeriodEnd(
            new DateTime(2026, 2, 1),
            new DateTime(2026, 3, 5));

        Assert.Equal(new DateTime(2026, 2, 28), result);
    }

    [Fact]
    public void GetPeriodStarts_AnchoredMonthly_ShouldFollowLeaseStartDay()
    {
        var result = ChargePeriodPolicy.GetPeriodStarts(
            new DateTime(2025, 10, 21),
            new DateTime(2026, 1, 10),
            new BillingSchedule(1, true)).ToList();

        Assert.Equal(
            [new DateTime(2025, 10, 21), new DateTime(2025, 11, 21), new DateTime(2025, 12, 21)],
            result);
    }

    [Fact]
    public void GetPeriodStarts_CalendarMonthly_ShouldIgnoreLeaseStartDay()
    {
        var result = ChargePeriodPolicy.GetPeriodStarts(
            new DateTime(2025, 10, 21),
            new DateTime(2025, 12, 10),
            new BillingSchedule(1, false)).ToList();

        Assert.Equal([new DateTime(2025, 10, 1), new DateTime(2025, 11, 1), new DateTime(2025, 12, 1)], result);
    }

    [Fact]
    public void GetPeriodEnd_AnchoredMonthly_ShouldUseDayBeforeNextAnchorAndClampToLeaseEnd()
    {
        var start = new DateTime(2026, 9, 21);
        var end = new DateTime(2026, 10, 10);
        var schedule = new BillingSchedule(1, true);

        Assert.Equal(new DateTime(2026, 10, 10), ChargePeriodPolicy.GetPeriodEnd(new DateTime(2026, 9, 21), start, end, schedule));
        Assert.Equal(
            new DateTime(2026, 10, 20),
            ChargePeriodPolicy.GetPeriodEnd(new DateTime(2026, 9, 21), start, new DateTime(2027, 9, 20), schedule));
    }
}
