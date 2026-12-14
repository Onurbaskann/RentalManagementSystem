using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Reporting;

namespace KiraTakip.Tests;

public class StatisticsServiceScheduleTests
{
    [Fact]
    public void ScheduleInputs_UseBusinessClockAndRespectDateBounds()
    {
        var clock = TestBusinessClock.At(new DateTimeOffset(2026, 1, 6, 9, 0, 0, TimeSpan.Zero));
        var service = new StatisticsService(null!, null!, null!, null!, null!, new TestOperationalPolicyProvider(), clock);
        var startDate = clock.Now.AddDays(-5);
        var endDate = clock.Now.AddDays(5);

        Assert.True(service.IsActive(new GetLeaseActiveStateInput(LeaseStatus.Active, startDate, clock.Now)));
        Assert.False(service.IsActive(new GetLeaseActiveStateInput(LeaseStatus.Active, startDate, clock.Now.AddSeconds(-1))));
        Assert.False(service.IsActive(new GetLeaseActiveStateInput(LeaseStatus.Draft, startDate, endDate)));
        Assert.Equal(5, service.GetRemainingDays(new GetLeaseRemainingDaysInput(endDate)));
        Assert.Equal(50, service.GetDurationPercentage(new GetLeaseDurationPercentageInput(startDate, endDate)));
    }
}
