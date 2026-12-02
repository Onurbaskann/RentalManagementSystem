using KiraTakip.Domain.Charges;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class ChargeCompositionPolicyTests
{
    private static ChargeDetailInput Input(int areaId, decimal unit, decimal multiplier, decimal kdv = 20m, int typeId = 1, CalculationMethod method = CalculationMethod.M2)
        => new(areaId, typeId, null, method, unit, multiplier, kdv);

    private static void AssertSumsMatch(ChargeLineResult line)
    {
        Assert.Equal(line.Details.Sum(d => d.Amount), line.Amount);
        Assert.Equal(line.Details.Sum(d => d.KdvAmount), line.KdvAmount);
        Assert.Equal(line.Amount + line.KdvAmount, line.TotalAmount);
    }

    [Fact]
    public void CalculateDetail_ShouldRoundAmountAndVatAndKeepMultiplier()
    {
        var result = ChargeCompositionPolicy.CalculateDetail(Input(31, 100.005m, 1.5m));

        Assert.Equal(150.01m, result.Amount);
        Assert.Equal(30.00m, result.KdvAmount);
        Assert.Equal(1.5m, result.Multiplier);
    }

    [Fact]
    public void Compose_MultiArea_DifferentUnitValues_ShouldClearMethodUnitAndMultiplier()
    {
        var lines = ChargeCompositionPolicy.Compose(new[] { Input(31, 400m, 80m), Input(32, 250m, 10m) });

        var line = Assert.Single(lines);
        Assert.Equal(34500m, line.Amount);
        Assert.Null(line.CalculationMethod);
        Assert.Null(line.UnitValue);
        Assert.Null(line.Multiplier);
        Assert.Equal(2, line.Details.Count);
        AssertSumsMatch(line);
    }

    [Fact]
    public void Compose_SameMethodAndUnitValue_ShouldSumMultipliers()
    {
        var lines = ChargeCompositionPolicy.Compose(new[] { Input(32, 400m, 80m), Input(31, 400m, 80m) });

        var line = Assert.Single(lines);
        Assert.Equal(CalculationMethod.M2, line.CalculationMethod);
        Assert.Equal(400m, line.UnitValue);
        Assert.Equal(160m, line.Multiplier);
        Assert.Equal(64000m, line.Amount);
        Assert.Equal(new[] { 31, 32 }, line.Details.Select(d => d.LeaseAreaId).ToArray());
        AssertSumsMatch(line);
    }

    [Fact]
    public void Compose_SameUnitValueButDifferentMethod_ShouldClearSummary()
    {
        var lines = ChargeCompositionPolicy.Compose(new[]
        {
            Input(31, 400m, 80m, method: CalculationMethod.M2),
            Input(32, 400m, 1m, method: CalculationMethod.Fixed)
        });

        var line = Assert.Single(lines);
        Assert.Null(line.CalculationMethod);
        Assert.Null(line.Multiplier);
    }

    [Fact]
    public void Compose_SingleDetail_ShouldFillSummary()
    {
        var line = Assert.Single(ChargeCompositionPolicy.Compose(new[] { Input(31, 400m, 80m) }));

        Assert.Equal(CalculationMethod.M2, line.CalculationMethod);
        Assert.Equal(400m, line.UnitValue);
        Assert.Equal(80m, line.Multiplier);
        Assert.Equal(32000m, line.Amount);
        Assert.Equal(6400m, line.KdvAmount);
        Assert.Equal(38400m, line.TotalAmount);
    }

    [Fact]
    public void Compose_DifferentVatRates_ShouldProduceSeparateOrderedLines()
    {
        var lines = ChargeCompositionPolicy.Compose(new[]
        {
            Input(31, 100m, 1m, kdv: 20m, typeId: 2),
            Input(32, 100m, 1m, kdv: 10m, typeId: 1),
            Input(33, 100m, 1m, kdv: 20m, typeId: 1)
        });

        Assert.Equal(
            new[] { (1, 10m), (1, 20m), (2, 20m) },
            lines.Select(l => (l.ChargeTypeId, l.KdvRate)).ToArray());
        Assert.All(lines, AssertSumsMatch);
    }

    [Fact]
    public void Compose_ShouldRoundVatPerDetailAndSumWithoutRecalculating()
    {
        var lines = ChargeCompositionPolicy.Compose(new[] { Input(31, 33.33m, 1m), Input(32, 33.33m, 1m) });

        var line = Assert.Single(lines);
        Assert.All(line.Details, d => Assert.Equal(6.67m, d.KdvAmount));
        Assert.Equal(66.66m, line.Amount);
        Assert.Equal(13.34m, line.KdvAmount);
        Assert.NotEqual(13.33m, line.KdvAmount);
        Assert.Equal(80.00m, line.TotalAmount);
        AssertSumsMatch(line);
    }

    [Fact]
    public void Compose_SameAreaTwiceInSameLine_ShouldThrow()
    {
        Assert.Throws<InvalidOperationException>(() =>
            ChargeCompositionPolicy.Compose(new[] { Input(31, 400m, 80m), Input(31, 250m, 10m) }));
    }

    [Fact]
    public void Compose_SameAreaInDifferentLines_ShouldBeAllowed()
    {
        var lines = ChargeCompositionPolicy.Compose(new[] { Input(31, 400m, 80m, typeId: 1), Input(31, 50m, 80m, typeId: 2) });

        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void Compose_EmptyInput_ShouldReturnEmptyList()
    {
        Assert.Empty(ChargeCompositionPolicy.Compose(Array.Empty<ChargeDetailInput>()));
    }

    [Fact]
    public void Compose_PrecomputedDetails_ShouldGroupWithoutRecalculating()
    {
        var details = new[]
        {
            new ChargeDetailResult(32, 1, 7, CalculationMethod.M2, 250m, 10m, 20m, 2000m, 400m),
            new ChargeDetailResult(31, 1, 6, CalculationMethod.M2, 400m, 80m, 20m, 32000m, 6400m),
            new ChargeDetailResult(31, 2, 8, CalculationMethod.Fixed, 50m, 1m, 0m, 50m, 0m)
        };

        var lines = ChargeCompositionPolicy.Compose(details);

        Assert.Equal(2, lines.Count);
        var rent = lines[0];
        Assert.Equal(1, rent.ChargeTypeId);
        Assert.Equal(34000m, rent.Amount);
        Assert.Equal(6800m, rent.KdvAmount);
        Assert.Equal(40800m, rent.TotalAmount);
        Assert.Null(rent.UnitValue);
        Assert.Null(rent.Multiplier);
        Assert.Equal(new[] { 31, 32 }, rent.Details.Select(d => d.LeaseAreaId));
        Assert.Equal(2, lines[1].ChargeTypeId);
        Assert.Equal(50m, lines[1].UnitValue);
    }
}
