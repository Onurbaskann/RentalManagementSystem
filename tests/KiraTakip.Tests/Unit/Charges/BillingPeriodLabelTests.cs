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
}
