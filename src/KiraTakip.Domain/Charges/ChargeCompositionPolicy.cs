using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Charges;

public sealed record ChargeDetailInput(
    int LeaseAreaId,
    int ChargeTypeId,
    int? LeaseRateId,
    CalculationMethod CalculationMethod,
    decimal UnitValue,
    decimal Multiplier,
    decimal KdvRate);

public sealed record ChargeDetailResult(
    int LeaseAreaId,
    int ChargeTypeId,
    int? LeaseRateId,
    CalculationMethod CalculationMethod,
    decimal UnitValue,
    decimal Multiplier,
    decimal KdvRate,
    decimal Amount,
    decimal KdvAmount);

public sealed record ChargeLineResult(
    int ChargeTypeId,
    decimal KdvRate,
    CalculationMethod? CalculationMethod,
    decimal? UnitValue,
    decimal? Multiplier,
    decimal Amount,
    decimal KdvAmount,
    decimal TotalAmount,
    IReadOnlyList<ChargeDetailResult> Details);

public static class ChargeCompositionPolicy
{
    public static ChargeDetailResult CalculateDetail(ChargeDetailInput input)
    {
        var calc = ChargeAmountPolicy.Calculate(input.UnitValue, input.Multiplier, input.KdvRate);

        return new ChargeDetailResult(
            input.LeaseAreaId,
            input.ChargeTypeId,
            input.LeaseRateId,
            input.CalculationMethod,
            input.UnitValue,
            input.Multiplier,
            input.KdvRate,
            calc.Amount,
            calc.VatAmount);
    }

    public static IReadOnlyList<ChargeLineResult> Compose(IEnumerable<ChargeDetailInput> details)
        => Compose(details.Select(CalculateDetail));

    public static IReadOnlyList<ChargeLineResult> Compose(IEnumerable<ChargeDetailResult> details)
    {
        return details
            .GroupBy(d => (d.ChargeTypeId, d.KdvRate))
            .OrderBy(g => g.Key.ChargeTypeId)
            .ThenBy(g => g.Key.KdvRate)
            .Select(BuildLine)
            .ToList();
    }

    private static ChargeLineResult BuildLine(IGrouping<(int ChargeTypeId, decimal KdvRate), ChargeDetailResult> group)
    {
        var ordered = group.OrderBy(d => d.LeaseAreaId).ToList();

        if (ordered.Select(d => d.LeaseAreaId).Distinct().Count() != ordered.Count)
        {
            throw new InvalidOperationException(
                "Aynı kalemde aynı sözleşme alanı birden fazla detay olarak gelemez.");
        }

        var amount = ordered.Sum(d => d.Amount);
        var kdvAmount = ordered.Sum(d => d.KdvAmount);

        var uniform = ordered.Select(d => (d.CalculationMethod, d.UnitValue)).Distinct().Count() == 1;

        return new ChargeLineResult(
            group.Key.ChargeTypeId,
            group.Key.KdvRate,
            uniform ? ordered[0].CalculationMethod : null,
            uniform ? ordered[0].UnitValue : null,
            uniform ? ordered.Sum(d => d.Multiplier) : null,
            amount,
            kdvAmount,
            amount + kdvAmount,
            ordered);
    }
}
