using KiraTakip.Domain.Charges;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class BillingPeriodPolicyTests
{
    [Fact]
    public void QuarterlyPeriodLengths_ShouldMatchRealDayCounts()
    {
        var start = new DateTime(2026, 8, 16);

        var lengths = Enumerable.Range(0, 8)
            .Select(i => BillingPeriodPolicy.GetPeriodDayCount(start, 3, i))
            .ToList();

        Assert.Equal([92, 92, 89, 92, 92, 92, 90, 92], lengths);
    }

    [Fact]
    public void GetPeriodStarts_ShouldUseFixedAnchorForMonthEnd()
    {
        var result = BillingPeriodPolicy.GetPeriodStarts(
            new DateTime(2026, 8, 31),
            new DateTime(2027, 6, 30),
            3).ToList();

        Assert.Equal(
            [
                new DateTime(2026, 8, 31),
                new DateTime(2026, 11, 30),
                new DateTime(2027, 2, 28),
                new DateTime(2027, 5, 31)
            ],
            result);
    }

    [Fact]
    public void GetPeriodEnd_ShouldBeNextStartMinusOneDay()
    {
        var anchor = new DateTime(2026, 8, 31);

        Assert.Equal(new DateTime(2026, 11, 29), BillingPeriodPolicy.GetPeriodEnd(anchor, 3, 0));
        Assert.Equal(new DateTime(2027, 2, 27), BillingPeriodPolicy.GetPeriodEnd(anchor, 3, 1));
        Assert.Equal(new DateTime(2027, 5, 30), BillingPeriodPolicy.GetPeriodEnd(anchor, 3, 2));
    }

    [Theory]
    [InlineData(2026, 8, 16, 2026, 8, 16)]
    [InlineData(2026, 11, 15, 2026, 8, 16)]
    [InlineData(2026, 11, 16, 2026, 11, 16)]
    [InlineData(2027, 2, 15, 2026, 11, 16)]
    [InlineData(2027, 2, 16, 2027, 2, 16)]
    public void GetContainingPeriodStart_ShouldReturnPeriodContainingDate(
        int y, int m, int d, int ey, int em, int ed)
    {
        var result = BillingPeriodPolicy.GetContainingPeriodStart(new DateTime(2026, 8, 16), 3, new DateTime(y, m, d));

        Assert.Equal(new DateTime(ey, em, ed), result);
    }

    [Fact]
    public void Prorate_LastQuarterlyPeriod_ShouldUseActualPeriodDays()
    {
        var start = new DateTime(2026, 8, 16);
        var end = new DateTime(2026, 12, 31);

        var amount = BillingPeriodPolicy.Prorate(90000m, new DateTime(2026, 11, 16), start, end, 3);

        Assert.Equal(45000.00m, amount);
        Assert.Equal(0.5m, BillingPeriodPolicy.CalculatePeriodMultiplier(new DateTime(2026, 11, 16), start, end, 3));
        Assert.Equal(
            new DateTime(2026, 12, 31),
            ChargePeriodPolicy.GetPeriodEnd(new DateTime(2026, 11, 16), start, end, new BillingSchedule(3, false)));
    }

    [Fact]
    public void Prorate_FullPeriod_ShouldReturnFullAmount()
    {
        var start = new DateTime(2026, 8, 16);
        var end = new DateTime(2027, 8, 15);

        Assert.Equal(90000m, BillingPeriodPolicy.Prorate(90000m, new DateTime(2026, 8, 16), start, end, 3));
        Assert.Equal(1m, BillingPeriodPolicy.CalculatePeriodMultiplier(new DateTime(2026, 11, 16), start, end, 3));
    }

    [Fact]
    public void Yearly_ShouldUseActualDaysOfLeapPeriod()
    {
        var start = new DateTime(2027, 3, 15);
        var end = new DateTime(2027, 6, 30);

        Assert.Equal(366, BillingPeriodPolicy.GetPeriodDayCount(start, 12, 0));
        Assert.Equal(new DateTime(2028, 3, 14), BillingPeriodPolicy.GetPeriodEnd(start, 12, 0));
        Assert.Equal(10800.00m, BillingPeriodPolicy.Prorate(36600m, start, start, end, 12));
    }

    [Fact]
    public void Monthly_ShouldDelegateToExistingCalendarMonthBehavior()
    {
        var start = new DateTime(2026, 1, 20);
        var end = new DateTime(2026, 3, 5);

        Assert.Equal(
            ChargePeriodPolicy.GetMonthlyPeriodStarts(start, end).ToList(),
            ChargePeriodPolicy.GetPeriodStarts(start, end, new BillingSchedule(1, false)).ToList());
        Assert.Equal(
            ChargePeriodPolicy.GetPeriodEnd(new DateTime(2026, 1, 1), end),
            ChargePeriodPolicy.GetPeriodEnd(new DateTime(2026, 1, 1), start, end, new BillingSchedule(1, false)));
        Assert.Equal(
            ChargeProrationPolicy.CalculatePeriodMultiplier(new DateTime(2026, 1, 1), start, end),
            ChargeProrationPolicy.CalculatePeriodMultiplier(new DateTime(2026, 1, 1), start, end, new BillingSchedule(1, false)));
    }

    [Fact]
    public void MonthlyAnchor_21st_ShouldProduceDayAnchoredPeriods()
    {
        var anchor = new DateTime(2025, 10, 21);

        var starts = BillingPeriodPolicy.GetPeriodStarts(anchor, new DateTime(2026, 1, 31), 1).ToList();

        Assert.Equal(
            [new DateTime(2025, 10, 21), new DateTime(2025, 11, 21), new DateTime(2025, 12, 21), new DateTime(2026, 1, 21)],
            starts);
        Assert.Equal(new DateTime(2025, 11, 20), BillingPeriodPolicy.GetPeriodEnd(anchor, 1, 0));
        Assert.Equal(new DateTime(2025, 12, 20), BillingPeriodPolicy.GetPeriodEnd(anchor, 1, 1));
    }

    [Fact]
    public void MonthlyAnchor_31st_ShouldClampToMonthEndWithoutDrift()
    {
        var anchor = new DateTime(2027, 1, 31);

        var starts = BillingPeriodPolicy.GetPeriodStarts(anchor, new DateTime(2027, 3, 31), 1).ToList();

        Assert.Equal([new DateTime(2027, 1, 31), new DateTime(2027, 2, 28), new DateTime(2027, 3, 31)], starts);
        Assert.Equal(new DateTime(2028, 2, 29), BillingPeriodPolicy.GetPeriodStart(new DateTime(2028, 1, 31), 1, 1));
        Assert.Equal(28, BillingPeriodPolicy.GetPeriodDayCount(anchor, 1, 0));
    }

    [Fact]
    public void MonthlyAnchor_1st_ShouldMatchCalendarMonths()
    {
        var start = new DateTime(2026, 3, 1);
        var end = new DateTime(2026, 8, 31);

        Assert.Equal(
            ChargePeriodPolicy.GetMonthlyPeriodStarts(start, end).ToList(),
            BillingPeriodPolicy.GetPeriodStarts(start, end, 1).ToList());
        Assert.Equal(new DateTime(2026, 3, 31), BillingPeriodPolicy.GetPeriodEnd(start, 1, 0));
        Assert.Equal(new DateTime(2026, 4, 30), BillingPeriodPolicy.GetPeriodEnd(start, 1, 1));
    }

    [Theory]
    [InlineData(2025, 11, 20, 2025, 10, 21)]
    [InlineData(2025, 11, 21, 2025, 11, 21)]
    [InlineData(2026, 1, 5, 2025, 12, 21)]
    public void MonthlyAnchor_GetContainingPeriodStart_ShouldReturnPeriodContainingDate(
        int y, int m, int d, int ey, int em, int ed)
        => Assert.Equal(
            new DateTime(ey, em, ed),
            BillingPeriodPolicy.GetContainingPeriodStart(new DateTime(2025, 10, 21), 1, new DateTime(y, m, d)));

    [Theory]
    [InlineData(ChargeTypeBehavior.MonthlyFixed, BillingPeriod.Quarterly, BillingPeriod.Yearly, 15000, 60000)]
    [InlineData(ChargeTypeBehavior.MonthlyFixed, BillingPeriod.Yearly, BillingPeriod.Quarterly, 60000, 15000)]
    [InlineData(ChargeTypeBehavior.MonthlyFixed, BillingPeriod.Quarterly, BillingPeriod.Monthly, 1000, 333.33)]
    [InlineData(ChargeTypeBehavior.FirstMonthOneTime, BillingPeriod.Quarterly, BillingPeriod.Yearly, 1000, 1000)]
    public void ConvertPeriodUnitValue_ShouldScaleOnlyMonthlyFixed(
        ChargeTypeBehavior behavior, BillingPeriod from, BillingPeriod to, decimal value, decimal expected)
        => Assert.Equal(expected, BillingPeriodPolicy.ConvertPeriodUnitValue(value, behavior, from, to));

    [Theory]
    [InlineData(ChargeTypeBehavior.MonthlyFixed, BillingPeriod.Yearly, 500, 6000)]
    [InlineData(ChargeTypeBehavior.FirstMonthOneTime, BillingPeriod.Yearly, 500, 500)]
    public void ToPeriodUnitValue_ShouldMultiplyOnlyMonthlyFixed(
        ChargeTypeBehavior behavior, BillingPeriod period, decimal monthly, decimal expected)
        => Assert.Equal(expected, BillingPeriodPolicy.ToPeriodUnitValue(monthly, behavior, period));
}
