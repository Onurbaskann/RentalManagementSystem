using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Services.Reporting;

namespace KiraTakip.Tests;

public class RentIncreaseInputServiceTests
{
    private static StatisticsService Service()
        => new(null!, null!, null!, null!, null!, null!, TestBusinessClock.Create());

    private static void AssertRejected(CalculateRentIncreaseInput input, string code, string field)
    {
        var exception = Assert.Throws<BusinessValidationException>(() => Service().CalculateRentIncrease(input));
        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
    }

    [Fact]
    public void NegativeAmount_Rejected()
        => AssertRejected(new(-0.01m, 10m, false, null), "RentIncrease.CurrentAmountNegative", "CurrentAmount");

    [Fact]
    public void AmountAboveMax_Rejected()
        => AssertRejected(
            new(LeaseInputRules.RentAmountMax + 0.01m, 10m, false, null),
            "RentIncrease.CurrentAmountTooLarge", "CurrentAmount");

    [Fact]
    public void NegativeInflation_Rejected()
        => AssertRejected(new(100m, -0.01m, false, null), "RentIncrease.InflationRateNegative", "InflationRate");

    [Fact]
    public void InflationAboveMax_Rejected()
        => AssertRejected(
            new(100m, LeaseInputRules.InflationRateMax + 0.01m, false, null),
            "RentIncrease.InflationRateTooLarge", "InflationRate");

    [Fact]
    public void InflationAdjustedAmount_MaxAccepted_AboveMaxRejected()
    {
        Assert.NotEqual(0m, Service().CalculateInflationAdjustedAmount(new(100m, LeaseInputRules.InflationRateMax)));
        var exception = Assert.Throws<BusinessException>(() => Service().CalculateInflationAdjustedAmount(
            new(100m, LeaseInputRules.InflationRateMax + 0.01m)));
        Assert.Equal("Lease.InvalidInflationRate", exception.Code);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("100.01")]
    public void VatOutOfRange_RejectedOnlyWhenApplied(string vat)
    {
        var rate = decimal.Parse(vat, System.Globalization.CultureInfo.InvariantCulture);
        AssertRejected(new(100m, 10m, true, rate), "RentIncrease.InvalidVatRate", "VatRate");
        Assert.NotNull(Service().CalculateRentIncrease(new(100m, 10m, false, rate)));
    }

    [Fact]
    public void BoundaryValues_Accepted()
    {
        var result = Service().CalculateRentIncrease(
            new(LeaseInputRules.RentAmountMax, LeaseInputRules.InflationRateMax, true, 100m));

        Assert.True(result.RentAfterInflation > LeaseInputRules.RentAmountMax);
        var zero = Service().CalculateRentIncrease(new(0m, 0m, true, 0m));
        Assert.Equal(0m, zero.RentAfterInflation);
    }
}
