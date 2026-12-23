using KiraTakip.Domain.Charges;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class ChargeProrationPolicyTests
{
    [Fact]
    public void CalculatePeriodMultiplier_ShouldReturnOneForFullMonth()
    {
        var result = ChargeProrationPolicy.CalculatePeriodMultiplier(
            new DateTime(2026, 1, 1),
            new DateTime(2026, 1, 1),
            new DateTime(2026, 1, 31));

        Assert.Equal(1m, result);
    }

    [Fact]
    public void CalculatePeriodMultiplier_ShouldUseInclusiveActiveDaysOverThirty()
    {
        var result = ChargeProrationPolicy.CalculatePeriodMultiplier(
            new DateTime(2026, 1, 1),
            new DateTime(2026, 1, 22),
            new DateTime(2026, 1, 31));

        Assert.Equal(10m / 30m, result);
    }

    [Fact]
    public void CalculatePeriodMultiplier_ShouldNotExceedOne()
    {
        var result = ChargeProrationPolicy.CalculatePeriodMultiplier(
            new DateTime(2026, 1, 1),
            new DateTime(2026, 1, 1),
            new DateTime(2026, 1, 30));

        Assert.Equal(1m, result);
    }

    [Fact]
    public void ResolveLineItemMultiplier_ShouldExcludeFirstMonthOneTimeChargeFromProration()
    {
        var result = ChargeProrationPolicy.ResolveLineItemMultiplier(
            ChargeTypeBehavior.FirstMonthOneTime,
            0.5m);

        Assert.Equal(1m, result);
    }

    [Fact]
    public void CalculatePeriodMultiplier_AnchoredMonthly_ShouldDivideByPeriodDayCount()
    {
        var schedule = new BillingSchedule(1, true);

        var shortPeriod = ChargeProrationPolicy.CalculatePeriodMultiplier(
            new DateTime(2025, 9, 21), new DateTime(2025, 9, 21), new DateTime(2025, 10, 10), schedule);
        var longPeriod = ChargeProrationPolicy.CalculatePeriodMultiplier(
            new DateTime(2026, 1, 21), new DateTime(2026, 1, 21), new DateTime(2026, 2, 10), schedule);
        var fullPeriod = ChargeProrationPolicy.CalculatePeriodMultiplier(
            new DateTime(2025, 9, 21), new DateTime(2025, 9, 21), new DateTime(2026, 9, 20), schedule);

        Assert.Equal(20m / 30m, shortPeriod);
        Assert.Equal(21m / 31m, longPeriod);
        Assert.Equal(1m, fullPeriod);
    }

    [Fact]
    public void CalculatePeriodMultiplier_CalendarMonthly_ShouldStillDivideByThirty()
    {
        var result = ChargeProrationPolicy.CalculatePeriodMultiplier(
            new DateTime(2026, 1, 1), new DateTime(2026, 1, 21), new DateTime(2026, 3, 5), new BillingSchedule(1, false));

        Assert.Equal(11m / 30m, result);
    }
}
