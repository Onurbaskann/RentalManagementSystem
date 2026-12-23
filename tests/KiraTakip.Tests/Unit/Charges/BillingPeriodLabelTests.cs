using KiraTakip.Domain.Charges;

namespace KiraTakip.Tests;

public class BillingPeriodLabelTests
{
    [Fact]
    public void Monthly_UsesMonthAndYear()
        => Assert.Equal("Ağustos 2026",
            BillingPeriodLabel.Format(new DateTime(2026, 8, 1), new DateTime(2026, 8, 31), 1));

    [Theory]
    [InlineData(3)]
    [InlineData(12)]
    public void MultiMonth_UsesDateRange(int months)
        => Assert.Equal("16.08.2026 – 15.11.2026",
            BillingPeriodLabel.Format(new DateTime(2026, 8, 16), new DateTime(2026, 11, 15), months));

    [Fact]
    public void AmountCaption_NamesThePeriod()
    {
        Assert.Equal("Aylık", BillingPeriodLabel.AmountCaption(1));
        Assert.Equal("Dönem bedeli (3 ay)", BillingPeriodLabel.AmountCaption(3));
        Assert.Equal("Dönem bedeli (12 ay)", BillingPeriodLabel.AmountCaption(12));
    }

    [Theory]
    [InlineData(2025, 10, 1, 2025, 10, 31)]
    [InlineData(2025, 10, 18, 2025, 10, 31)]
    public void Monthly_WithinSingleMonth_UsesMonthAndYear(int sy, int sm, int sd, int ey, int em, int ed)
        => Assert.Equal("Ekim 2025",
            BillingPeriodLabel.Format(new DateTime(sy, sm, sd), new DateTime(ey, em, ed), 1));

    [Fact]
    public void Monthly_SpanningTwoMonths_UsesDateRange()
        => Assert.Equal("21.10.2025 – 20.11.2025",
            BillingPeriodLabel.Format(new DateTime(2025, 10, 21), new DateTime(2025, 11, 20), 1));

    [Fact]
    public void NonLeaseCharge_WithZeroMonths_AlwaysUsesMonthAndYear()
        => Assert.Equal("Ekim 2025",
            BillingPeriodLabel.Format(new DateTime(2025, 10, 31), new DateTime(2025, 11, 1), 0));
}
