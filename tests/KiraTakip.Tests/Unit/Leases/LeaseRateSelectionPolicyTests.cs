using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Leases;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class LeaseRateSelectionPolicyTests
{
    private static readonly BillingSchedule Calendar = new(1, false);
    private static readonly BillingSchedule Quarterly = new(3, false);
    private static readonly BillingSchedule Yearly = new(12, false);
    private static readonly BillingSchedule Anchored = new(1, true);

    private const int AreaId = 31;
    private const int TypeId = 1;
    private static readonly DateTime March = new(2026, 3, 1);
    private static readonly DateTime June = new(2026, 6, 1);
    private static readonly DateTime August = new(2026, 8, 1);

    private static LeaseRateRow Row(int id, DateTime from, LeaseRateSource source = LeaseRateSource.LeaseSpecific, int areaId = AreaId, int typeId = TypeId)
        => new(id, areaId, typeId, from, source);

    private static LeaseRateSelection Select(IEnumerable<LeaseRateRow> rows, DateTime month, ChargeTypeBehavior behavior = ChargeTypeBehavior.MonthlyFixed, DateTime? leaseStart = null)
        => LeaseRateSelectionPolicy.SelectForMonth(rows, AreaId, TypeId, month, behavior, leaseStart ?? March, Calendar);

    [Fact]
    public void SelectForMonth_ShouldPickLatestStartedRow()
    {
        var rows = new[] { Row(1, March), Row(2, June) };

        var result = Select(rows, new DateTime(2026, 7, 1));

        Assert.Equal(LeaseRateSelectionKind.Selected, result.Kind);
        Assert.Equal(2, result.Row!.Id);
    }

    [Fact]
    public void SelectForMonth_ShouldNotPickFutureRow()
    {
        var rows = new[] { Row(1, March), Row(2, June) };

        var result = Select(rows, new DateTime(2026, 5, 1));

        Assert.Equal(1, result.Row!.Id);
    }

    [Fact]
    public void SelectForMonth_ShouldReturnOutOfScope_WhenNoRowStarted()
    {
        var result = Select(new[] { Row(1, June) }, March);

        Assert.Equal(LeaseRateSelectionKind.OutOfScope, result.Kind);
        Assert.Null(result.Row);
    }

    [Fact]
    public void SelectForMonth_ShouldReturnOutOfScope_WhenNoRows()
    {
        var result = Select(Array.Empty<LeaseRateRow>(), March);

        Assert.Equal(LeaseRateSelectionKind.OutOfScope, result.Kind);
    }

    [Fact]
    public void SelectForMonth_ShouldReturnNotCharged_WithoutFallingBackToOlderPrice()
    {
        var rows = new[] { Row(1, March), Row(2, June, LeaseRateSource.NotCharged) };

        var result = Select(rows, new DateTime(2026, 7, 1));

        Assert.Equal(LeaseRateSelectionKind.NotCharged, result.Kind);
        Assert.Equal(2, result.Row!.Id);
    }

    [Fact]
    public void SelectForMonth_ShouldSelectNewPrice_AfterNotChargedRow()
    {
        var rows = new[]
        {
            Row(1, March),
            Row(2, June, LeaseRateSource.NotCharged),
            Row(3, new DateTime(2026, 9, 1))
        };

        var result = Select(rows, new DateTime(2026, 9, 1));

        Assert.Equal(LeaseRateSelectionKind.Selected, result.Kind);
        Assert.Equal(3, result.Row!.Id);
    }

    [Theory]
    [InlineData(2026, 3, LeaseRateSelectionKind.Selected)]
    [InlineData(2026, 4, LeaseRateSelectionKind.NotThisMonth)]
    [InlineData(2027, 3, LeaseRateSelectionKind.NotThisMonth)]
    public void SelectForMonth_FirstMonthOneTime_ShouldOnlyApplyInLeaseStartMonth(int year, int month, LeaseRateSelectionKind expected)
    {
        var rows = new[] { Row(1, March) };

        var result = Select(rows, new DateTime(year, month, 1), ChargeTypeBehavior.FirstMonthOneTime, new DateTime(2026, 3, 17));

        Assert.Equal(expected, result.Kind);
        Assert.Equal(1, result.Row!.Id);
    }

    [Fact]
    public void SelectForMonth_ShouldIgnoreOtherAreaAndType()
    {
        var rows = new[]
        {
            Row(1, March, areaId: 99),
            Row(2, March, typeId: 99),
            Row(3, March)
        };

        var result = Select(rows, March);

        Assert.Equal(3, result.Row!.Id);
    }

    [Theory]
    [InlineData(2026, 3, 15, 0)]
    [InlineData(2026, 3, 1, 5)]
    public void SelectForMonth_ShouldThrow_WhenMonthStartIsNotFirstMidnight(int year, int month, int day, int hour)
    {
        Assert.Throws<ArgumentException>(() =>
            Select(new[] { Row(1, March) }, new DateTime(year, month, day, hour, 0, 0)));
    }

    [Fact]
    public void SelectForMonth_ShouldThrow_WhenDuplicateEffectiveFrom()
    {
        var rows = new[] { Row(1, March), Row(2, March) };

        Assert.Throws<InvalidOperationException>(() => Select(rows, March));
    }

    [Theory]
    [InlineData(5, 1, 400)]
    [InlineData(6, 2, 450)]
    [InlineData(7, 2, 450)]
    [InlineData(8, 3, 500)]
    public void SelectForMonth_K64Example_ShouldFollowEachPriceStart(int month, int expectedId, int expectedPrice)
    {
        var prices = new Dictionary<int, int> { [1] = 400, [2] = 450, [3] = 500 };
        var rows = new[] { Row(1, March), Row(2, June), Row(3, August) };

        var result = Select(rows, new DateTime(2026, month, 1));

        Assert.Equal(expectedId, result.Row!.Id);
        Assert.Equal(expectedPrice, prices[result.Row.Id]);
    }

    [Theory]
    [InlineData(2026, 3, 1, 2026, 3, 1)]
    [InlineData(2026, 3, 15, 2026, 4, 1)]
    [InlineData(2026, 12, 31, 2027, 1, 1)]
    public void EffectiveMonthForExtension_ShouldReturnFirstOfSameOrNextMonth(int y, int m, int d, int ey, int em, int ed)
    {
        var result = LeaseRateSelectionPolicy.EffectiveMonthForExtension(new DateTime(y, m, d), Calendar);

        Assert.Equal(new DateTime(ey, em, ed), result);
    }

    [Fact]
    public void RegenerationWindows_ShouldEndAtNextFutureRow()
    {
        var windows = LeaseRateSelectionPolicy.RegenerationWindows(
            June, new[] { new RateKey(AreaId, TypeId) }, new[] { Row(1, March), Row(2, August) }, Calendar);

        var window = Assert.Single(windows);
        Assert.Equal(June, window.From);
        Assert.Equal(August, window.UntilExclusive);
        Assert.Null(window.ExistingRowIdAtFrom);
    }

    [Fact]
    public void RegenerationWindows_ShouldBeOpenEnded_WhenNoFutureRow()
    {
        var windows = LeaseRateSelectionPolicy.RegenerationWindows(
            June, new[] { new RateKey(AreaId, TypeId) }, new[] { Row(1, March) }, Calendar);

        Assert.Null(Assert.Single(windows).UntilExclusive);
    }

    [Fact]
    public void RegenerationWindows_ShouldReportExistingRowAtSelectedMonth()
    {
        var windows = LeaseRateSelectionPolicy.RegenerationWindows(
            June, new[] { new RateKey(AreaId, TypeId) }, new[] { Row(1, March), Row(7, June) }, Calendar);

        Assert.Equal(7, Assert.Single(windows).ExistingRowIdAtFrom);
    }

    [Fact]
    public void RegenerationWindows_NotChargedFutureRow_ShouldBeBoundary()
    {
        var windows = LeaseRateSelectionPolicy.RegenerationWindows(
            June,
            new[] { new RateKey(AreaId, TypeId) },
            new[] { Row(1, March), Row(2, August, LeaseRateSource.NotCharged), Row(3, new DateTime(2026, 10, 1)) },
            Calendar);

        Assert.Equal(August, Assert.Single(windows).UntilExclusive);
    }

    [Fact]
    public void RegenerationWindows_ShouldIgnoreOtherKeysRows()
    {
        var windows = LeaseRateSelectionPolicy.RegenerationWindows(
            June, new[] { new RateKey(AreaId, TypeId) }, new[] { Row(1, August, areaId: 99), Row(2, June, typeId: 99) }, Calendar);

        var window = Assert.Single(windows);
        Assert.Null(window.UntilExclusive);
        Assert.Null(window.ExistingRowIdAtFrom);
    }

    [Fact]
    public void RegenerationWindows_ShouldDeduplicateAndOrderKeys()
    {
        var keys = new[]
        {
            new RateKey(32, 2), new RateKey(31, 3), new RateKey(31, 1), new RateKey(32, 2)
        };

        var windows = LeaseRateSelectionPolicy.RegenerationWindows(June, keys, Array.Empty<LeaseRateRow>(), Calendar);

        Assert.Equal(
            new[] { (31, 1), (31, 3), (32, 2) },
            windows.Select(w => (w.LeaseAreaId, w.ChargeTypeId)).ToArray());
    }

    [Fact]
    public void RegenerationWindows_ShouldThrow_WhenSelectedMonthIsNotFirst()
    {
        Assert.Throws<ArgumentException>(() =>
            LeaseRateSelectionPolicy.RegenerationWindows(
                new DateTime(2026, 6, 10), new[] { new RateKey(AreaId, TypeId) }, Array.Empty<LeaseRateRow>(), Calendar));
    }

    private static readonly DateTime QuarterLeaseStart = new(2026, 8, 16);
    private static readonly DateTime QuarterPeriodStart = new(2026, 11, 16);

    [Fact]
    public void SelectForMonth_Quarterly_ShouldPickRowEffectiveFromContainingMonthStart()
    {
        var rows = new[] { Row(1, August), Row(2, new DateTime(2026, 11, 1)), Row(3, new DateTime(2026, 12, 1)) };

        var result = LeaseRateSelectionPolicy.SelectForMonth(
            rows, AreaId, TypeId, QuarterPeriodStart, ChargeTypeBehavior.MonthlyFixed, QuarterLeaseStart, Quarterly);

        Assert.Equal(LeaseRateSelectionKind.Selected, result.Kind);
        Assert.Equal(2, result.Row!.Id);
    }

    [Fact]
    public void SelectForMonth_Quarterly_ShouldNotPickRowStartingInNextMonth()
    {
        var rows = new[] { Row(1, August), Row(3, new DateTime(2026, 12, 1)) };

        var result = LeaseRateSelectionPolicy.SelectForMonth(
            rows, AreaId, TypeId, QuarterPeriodStart, ChargeTypeBehavior.MonthlyFixed, QuarterLeaseStart, Quarterly);

        Assert.Equal(1, result.Row!.Id);
    }

    [Fact]
    public void SelectForMonth_Monthly_ShouldStillRequireMonthStart()
    {
        Assert.Throws<ArgumentException>(() =>
            LeaseRateSelectionPolicy.SelectForMonth(
                Array.Empty<LeaseRateRow>(), AreaId, TypeId, QuarterPeriodStart,
                ChargeTypeBehavior.MonthlyFixed, QuarterLeaseStart, Calendar));
    }

    [Fact]
    public void RegenerationWindows_Quarterly_ShouldUseContainingMonthForBoundariesAndExistingRow()
    {
        var windows = LeaseRateSelectionPolicy.RegenerationWindows(
            QuarterPeriodStart,
            new[] { new RateKey(AreaId, TypeId) },
            new[] { Row(1, August), Row(7, new DateTime(2026, 11, 1)), Row(2, new DateTime(2027, 2, 1)) },
            Quarterly);

        var window = Assert.Single(windows);
        Assert.Equal(QuarterPeriodStart, window.From);
        Assert.Equal(new DateTime(2027, 2, 1), window.UntilExclusive);
        Assert.Equal(7, window.ExistingRowIdAtFrom);
    }

    [Theory]
    [InlineData(2026, 11, 21, 2027, 2, 1)]
    [InlineData(2027, 1, 1, 2027, 2, 1)]
    [InlineData(2026, 11, 16, 2026, 11, 1)]
    public void EffectiveMonthForExtension_Quarterly_ShouldUsePeriodStartMonth(
        int y, int m, int d, int ey, int em, int ed)
    {
        var result = LeaseRateSelectionPolicy.EffectiveMonthForExtension(new DateTime(y, m, d), Quarterly, QuarterLeaseStart);

        Assert.Equal(new DateTime(ey, em, ed), result);
    }

    [Theory]
    [InlineData(2027, 3, 1, 2027, 8, 1)]
    [InlineData(2027, 8, 16, 2027, 8, 1)]
    public void EffectiveMonthForExtension_Yearly_ShouldUsePeriodStartMonth(
        int y, int m, int d, int ey, int em, int ed)
    {
        var result = LeaseRateSelectionPolicy.EffectiveMonthForExtension(new DateTime(y, m, d), Yearly, QuarterLeaseStart);

        Assert.Equal(new DateTime(ey, em, ed), result);
    }

    [Fact]
    public void EffectiveMonthForExtension_Quarterly_ShouldBeAfterContainingPeriodMonthOfEnd()
    {
        var end = new DateTime(2026, 11, 20);
        var oldMonth = BillingPeriodPolicy.GetContainingPeriodStart(QuarterLeaseStart, 3, end);

        var effective = LeaseRateSelectionPolicy.EffectiveMonthForExtension(end.AddDays(1), Quarterly, QuarterLeaseStart);

        Assert.True(effective > new DateTime(oldMonth.Year, oldMonth.Month, 1));
    }

    [Fact]
    public void SelectForMonth_Anchored_PeriodStartingNovember21_ShouldTakeNovemberRow()
    {
        var leaseStart = new DateTime(2026, 10, 21);
        var rows = new[] { Row(1, new DateTime(2026, 10, 1)), Row(2, new DateTime(2026, 11, 1)) };

        var november = LeaseRateSelectionPolicy.SelectForMonth(
            rows, AreaId, TypeId, new DateTime(2026, 11, 21), ChargeTypeBehavior.MonthlyFixed, leaseStart, Anchored);
        var october = LeaseRateSelectionPolicy.SelectForMonth(
            rows, AreaId, TypeId, new DateTime(2026, 10, 21), ChargeTypeBehavior.MonthlyFixed, leaseStart, Anchored);

        Assert.Equal(2, november.Row!.Id);
        Assert.Equal(1, october.Row!.Id);
    }

    [Fact]
    public void SelectForMonth_Calendar_MidMonthDate_StillRequiresMonthStart()
    {
        var rows = new[] { Row(1, new DateTime(2026, 10, 1)) };

        Assert.Throws<ArgumentException>(() => LeaseRateSelectionPolicy.SelectForMonth(
            rows, AreaId, TypeId, new DateTime(2026, 11, 21), ChargeTypeBehavior.MonthlyFixed, new DateTime(2026, 10, 21), Calendar));
    }

    [Fact]
    public void RegenerationWindows_Anchored_ShouldUseContainingMonthWithoutMonthStartError()
    {
        var windows = LeaseRateSelectionPolicy.RegenerationWindows(
            new DateTime(2026, 11, 21),
            new[] { new RateKey(AreaId, TypeId) },
            new[] { Row(1, new DateTime(2026, 10, 1)), Row(7, new DateTime(2026, 11, 1)), Row(2, new DateTime(2027, 2, 1)) },
            Anchored);

        var window = Assert.Single(windows);
        Assert.Equal(new DateTime(2026, 11, 21), window.From);
        Assert.Equal(new DateTime(2027, 2, 1), window.UntilExclusive);
        Assert.Equal(7, window.ExistingRowIdAtFrom);
    }

    [Theory]
    [InlineData(2026, 11, 21, 2026, 11, 1)]
    [InlineData(2026, 11, 22, 2026, 12, 1)]
    public void EffectiveMonthForExtension_Anchored_ShouldReturnFirstOfNextPeriodStartMonth(
        int y, int m, int d, int ey, int em, int ed)
    {
        var result = LeaseRateSelectionPolicy.EffectiveMonthForExtension(
            new DateTime(y, m, d), Anchored, new DateTime(2025, 10, 21));

        Assert.Equal(new DateTime(ey, em, ed), result);
    }
}
