using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Leases;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class FrozenRateAmountPolicyPeriodTests
{
    private static readonly DateTime LeaseStart = new(2026, 8, 16);

    private static decimal Total(DateTime date, int periodMonths, bool anchored = false)
    {
        var rates = new List<LeaseRate>
        {
            Rate(1, new DateTime(2026, 8, 1), 90_000m),
            Rate(2, new DateTime(2026, 11, 1), 99_000m)
        };
        var areas = new Dictionary<int, FrozenAreaPricingInfo>
        {
            [10] = new(1, 10, 100m, 100m, LeaseStart, 5, false)
        };
        var chargeTypes = new Dictionary<int, ChargeType>
        {
            [7] = new() { Id = 7, Code = "KIRA", Behavior = ChargeTypeBehavior.MonthlyFixed }
        };
        return FrozenRateAmountPolicy.MonthlyTotal(rates, areas, chargeTypes, date, LeaseStart, false, new BillingSchedule(periodMonths, anchored));
    }

    private static LeaseRate Rate(int id, DateTime effectiveFrom, decimal unitValue) => new()
    {
        Id = id,
        LeaseId = 1,
        LeaseAreaId = 10,
        ChargeTypeId = 7,
        EffectiveFrom = effectiveFrom,
        CalculationMethod = CalculationMethod.Fixed,
        UnitValue = unitValue,
        Source = LeaseRateSource.LeaseSpecific
    };

    [Fact]
    public void Quarterly_DateBeforePeriodStartInNovember_UsesPreviousPeriodRate()
        => Assert.Equal(90_000m, Total(new DateTime(2026, 11, 10), 3));

    [Fact]
    public void Quarterly_DateInsideNewPeriod_UsesNewPeriodRate()
        => Assert.Equal(99_000m, Total(new DateTime(2026, 11, 20), 3));

    [Fact]
    public void Monthly_KeepsMonthStartSelection()
        => Assert.Equal(99_000m, Total(new DateTime(2026, 11, 1), 1));

    [Fact]
    public void AnchoredMonthly_MonthlyTotal_UsesPeriodStartMonthRate()
    {
        Assert.Equal(90_000m, Total(new DateTime(2026, 11, 10), 1, anchored: true));
        Assert.Equal(99_000m, Total(new DateTime(2026, 11, 20), 1, anchored: true));
    }
}
