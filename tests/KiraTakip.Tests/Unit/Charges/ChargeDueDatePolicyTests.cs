using KiraTakip.Domain.Charges;

namespace KiraTakip.Tests;

public class ChargeDueDatePolicyTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 6)]
    [InlineData(30, 31)]
    public void PeriodStartAfterLeaseStart_AddsGraceDaysToPeriodStart(int graceDays, int expectedDay)
    {
        var periodStart = new DateTime(2026, 1, 1);

        var result = ChargeDueDatePolicy.Calculate(periodStart, new DateTime(2025, 6, 18), graceDays);

        Assert.Equal(new DateTime(2026, 1, expectedDay), result);
    }

    [Fact]
    public void PartialFirstPeriod_UsesLeaseStartAsBase()
    {
        var result = ChargeDueDatePolicy.Calculate(new DateTime(2026, 10, 1), new DateTime(2026, 10, 21), 15);

        Assert.Equal(new DateTime(2026, 11, 5), result);
    }

    [Fact]
    public void LeaseStartMidPeriod_ZeroGrace_DueOnLeaseStart()
    {
        var result = ChargeDueDatePolicy.Calculate(new DateTime(2026, 10, 1), new DateTime(2026, 10, 18), 0);

        Assert.Equal(new DateTime(2026, 10, 18), result);
    }

    [Fact]
    public void GraceCrossesMonthAndYearBoundary()
    {
        var result = ChargeDueDatePolicy.Calculate(new DateTime(2026, 12, 1), new DateTime(2026, 1, 1), 30);

        Assert.Equal(new DateTime(2026, 12, 31), result);
    }
}
