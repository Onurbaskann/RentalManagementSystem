using KiraTakip.Domain.Charges;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class BillingScheduleTests
{
    [Theory]
    [InlineData(BillingPeriod.Monthly, false, 1, false, true)]
    [InlineData(BillingPeriod.Monthly, true, 1, true, false)]
    [InlineData(BillingPeriod.Quarterly, true, 3, false, false)]
    [InlineData(BillingPeriod.Yearly, false, 12, false, false)]
    public void From_ShouldApplyAnchorOnlyToMonthly(
        BillingPeriod period, bool setting, int months, bool anchored, bool calendarMonthly)
    {
        var schedule = BillingSchedule.From(period, setting);

        Assert.Equal(months, schedule.Months);
        Assert.Equal(anchored, schedule.AnchoredMonthly);
        Assert.Equal(calendarMonthly, schedule.IsCalendarMonthly);
    }
}
