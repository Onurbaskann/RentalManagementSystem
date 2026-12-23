using KiraTakip.Domain.Charges;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Leases;

public sealed record FrozenAreaPricingInfo(
    int LeaseId,
    int LeaseAreaId,
    decimal SpaceArea,
    decimal RentedArea,
    DateTime LeaseStartDate,
    int SpaceId,
    bool IsInLeaseGroup,
    BillingPeriod BillingPeriod = BillingPeriod.Monthly);

public static class FrozenRateAmountPolicy
{
    public static decimal BaseAmount(LeaseRate rate, decimal spaceArea, decimal rentedArea, bool isInLeaseGroup)
        => LeaseRatePolicy.CalculateBaseAmount(
            rate.CalculationMethod!.Value,
            rate.UnitValue!.Value,
            spaceArea,
            rentedArea,
            rate.Source == LeaseRateSource.LeaseSpecific,
            isInLeaseGroup);

    public static decimal Multiplier(LeaseRate rate, decimal spaceArea, decimal rentedArea, bool isInLeaseGroup)
        => LeaseRatePolicy.CalculateMultiplier(
            rate.CalculationMethod!.Value,
            spaceArea,
            rentedArea,
            rate.Source == LeaseRateSource.LeaseSpecific,
            isInLeaseGroup);

    public static decimal FullMonthAmount(LeaseRate rate, decimal spaceArea, decimal rentedArea, bool isInLeaseGroup)
        => Math.Round(BaseAmount(rate, spaceArea, rentedArea, isInLeaseGroup), 2);

    public static decimal MonthlyTotal(
        IReadOnlyCollection<LeaseRate> frozenRates,
        IReadOnlyDictionary<int, FrozenAreaPricingInfo> areas,
        IReadOnlyDictionary<int, ChargeType> chargeTypes,
        DateTime monthStart,
        DateTime leaseStartDate,
        bool isRentFree,
        BillingSchedule schedule)
    {
        var selectionDate = !schedule.IsCalendarMonthly
            ? BillingPeriodPolicy.GetContainingPeriodStart(
                leaseStartDate, schedule.Months, monthStart.Date < leaseStartDate.Date ? leaseStartDate : monthStart)
            : monthStart;
        var rows = frozenRates
            .Where(rate => areas.ContainsKey(rate.LeaseAreaId))
            .Select(rate => new LeaseRateRow(rate.Id, rate.LeaseAreaId, rate.ChargeTypeId, rate.EffectiveFrom, rate.Source))
            .ToList();
        var ratesById = frozenRates.ToDictionary(rate => rate.Id);

        decimal total = 0m;
        foreach (var key in rows
            .Select(row => new RateKey(row.LeaseAreaId, row.ChargeTypeId))
            .Distinct())
        {
            if (!chargeTypes.TryGetValue(key.ChargeTypeId, out var chargeType)) continue;
            if (chargeType.Behavior != ChargeTypeBehavior.MonthlyFixed) continue;
            if (!LeaseBillingPolicy.ShouldIncludeChargeType(isRentFree, chargeType.Code)) continue;

            var selection = LeaseRateSelectionPolicy.SelectForMonth(
                rows, key.LeaseAreaId, key.ChargeTypeId, selectionDate, chargeType.Behavior, leaseStartDate, schedule);
            if (selection.Kind != LeaseRateSelectionKind.Selected) continue;

            var area = areas[key.LeaseAreaId];
            total += FullMonthAmount(ratesById[selection.Row!.Id], area.SpaceArea, area.RentedArea, area.IsInLeaseGroup);
        }

        return total;
    }
}
