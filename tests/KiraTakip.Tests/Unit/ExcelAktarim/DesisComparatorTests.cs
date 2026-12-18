using KiraTakip.ExcelAktarim.Desis;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class DesisComparatorTests
{
    private static readonly DateTime P1 = new(2026, 1, 1);
    private static readonly DateTime P2 = new(2026, 4, 1);

    private static DesisChargeRow Desis(
        DateTime start, decimal net, decimal vat, string status = DesisConstants.ChargeStatusOpen, decimal? remaining = null)
        => new(1, 1, 7, DesisConstants.ChargeTypeRent, status, start, start.AddMonths(3).AddDays(-1), start,
            net, vat, net + vat, remaining);

    private static SystemChargeSnapshot Sys(DateTime start, decimal net, decimal vat, bool prorated = false)
        => new(start, start.AddMonths(3).AddDays(-1), net, vat, net + vat, prorated);

    [Fact]
    public void Identical_NoDifferences()
    {
        var r = DesisComparator.Compare(7, [Desis(P1, 1000m, 200m)], [Sys(P1, 1000m, 200m)], 1);

        Assert.False(r.IsBlocking);
        Assert.Empty(r.Differences);
        Assert.Empty(r.Report);
    }

    [Fact]
    public void Threshold_EightPoints_008Passes()
    {
        var r = DesisComparator.Compare(7, [Desis(P1, 1000m, 0m)], [Sys(P1, 1000.08m, 0m)], 8);

        Assert.False(r.IsBlocking);
        Assert.Equal(DesisDifferenceKind.Tolerated, Assert.Single(r.Differences).Kind);
        Assert.Single(r.Report);
    }

    [Fact]
    public void Threshold_EightPoints_009Blocks()
    {
        var r = DesisComparator.Compare(7, [Desis(P1, 1000m, 0m)], [Sys(P1, 1000.09m, 0m)], 8);

        Assert.True(r.IsBlocking);
        Assert.Contains(r.Report, l => l.Category == DesisReportCategory.Rejected);
    }

    [Fact]
    public void ProratedPeriod_DifferenceIsExpected()
    {
        var r = DesisComparator.Compare(7, [Desis(P1, 1000m, 200m)], [Sys(P1, 1033.33m, 206.67m, prorated: true)], 1);

        Assert.False(r.IsBlocking);
        Assert.Equal(DesisDifferenceKind.ProratedExpected, Assert.Single(r.Differences).Kind);
    }

    [Fact]
    public void NonProratedPeriod_DifferenceBlocks()
    {
        var r = DesisComparator.Compare(7, [Desis(P1, 1000m, 200m)], [Sys(P1, 1033.33m, 206.67m)], 1);

        Assert.True(r.IsBlocking);
    }

    [Fact]
    public void ProratedFlagOnOtherPeriod_DoesNotExcuseBlockingPeriod()
    {
        var r = DesisComparator.Compare(
            7,
            [Desis(P1, 1000m, 200m), Desis(P2, 1000m, 200m)],
            [Sys(P1, 1000m, 200m, prorated: true), Sys(P2, 1100m, 220m)],
            1);

        Assert.True(r.IsBlocking);
    }

    [Fact]
    public void VatDifference_Blocks()
    {
        var r = DesisComparator.Compare(7, [Desis(P1, 1000m, 200m)], [Sys(P1, 1000m, 0m)], 1);

        Assert.True(r.IsBlocking);
        var diff = Assert.Single(r.Differences);
        Assert.Equal(0m, diff.NetDifference);
        Assert.Equal(-200m, diff.VatDifference);
    }

    [Fact]
    public void MissingInSystem_Blocks()
    {
        var r = DesisComparator.Compare(7, [Desis(P1, 1000m, 0m), Desis(P2, 1000m, 0m)], [Sys(P1, 1000m, 0m)], 1);

        Assert.True(r.IsBlocking);
        Assert.Contains(r.Differences, d => d.PeriodStart == P2 && d.Kind == DesisDifferenceKind.Blocking);
    }

    [Fact]
    public void ExtraInSystem_Blocks()
    {
        var r = DesisComparator.Compare(7, [Desis(P1, 1000m, 0m)], [Sys(P1, 1000m, 0m), Sys(P2, 1000m, 0m)], 1);

        Assert.True(r.IsBlocking);
        Assert.Contains(r.Differences, d => d.PeriodStart == P2 && d.Kind == DesisDifferenceKind.Blocking);
    }

    [Fact]
    public void PaidExceedsNewAmount_Listed()
    {
        var r = DesisComparator.Compare(
            7,
            [Desis(P1, 1000m, 200m, DesisConstants.ChargeStatusPaid)],
            [Sys(P1, 966.67m, 193.33m, prorated: true)],
            1);

        Assert.False(r.IsBlocking);
        var overrun = Assert.Single(r.PaymentOverruns);
        Assert.Equal(1200m, overrun.PaidAmount);
        Assert.Equal(1160m, overrun.SystemTotal);
    }

    [Fact]
    public void PartialPaymentWithinNewAmount_NotListed()
    {
        var r = DesisComparator.Compare(
            7,
            [Desis(P1, 1000m, 200m, DesisConstants.ChargeStatusPartial, remaining: 700m)],
            [Sys(P1, 966.67m, 193.33m, prorated: true)],
            1);

        Assert.Empty(r.PaymentOverruns);
    }
}
