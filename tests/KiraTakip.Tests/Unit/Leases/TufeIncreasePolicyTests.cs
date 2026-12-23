using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Leases;

namespace KiraTakip.Tests;

public class TufeIncreasePolicyTests
{
    private static readonly BillingSchedule Calendar = new(1, false);
    private static readonly BillingSchedule Anchored = new(1, true);

    [Fact]
    public void Calendar_RegenerationStart_IsNextMonthFirstWhenAnniversaryIsMidMonth()
    {
        var start = new DateTime(2025, 10, 21);
        var anniversary = TufeIncreasePolicy.NextAnniversary(start, 0);

        Assert.Equal(new DateTime(2026, 11, 1), TufeIncreasePolicy.RegenerationStart(anniversary, start, Calendar));
        Assert.Equal(new DateTime(2026, 11, 1), TufeIncreasePolicy.EffectiveFrom(anniversary, start, Calendar));
    }

    [Fact]
    public void Anchored_RegenerationStart_IsPeriodStartOnAnniversary()
    {
        var start = new DateTime(2025, 10, 21);
        var anniversary = TufeIncreasePolicy.NextAnniversary(start, 0);

        Assert.Equal(new DateTime(2026, 10, 21), anniversary);
        Assert.Equal(new DateTime(2026, 10, 21), TufeIncreasePolicy.RegenerationStart(anniversary, start, Anchored));
        Assert.Equal(new DateTime(2026, 10, 1), TufeIncreasePolicy.EffectiveFrom(anniversary, start, Anchored));
    }

    [Fact]
    public void Anchored_LeapDayAnchor_AnniversaryFallsOnPeriodStart()
    {
        var start = new DateTime(2024, 2, 29);
        var anniversary = TufeIncreasePolicy.NextAnniversary(start, 0);

        Assert.Equal(new DateTime(2025, 2, 28), anniversary);
        Assert.Equal(anniversary, TufeIncreasePolicy.RegenerationStart(anniversary, start, Anchored));
    }

    [Fact]
    public void IsPending_Anchored_TrueOnAnniversaryEvenWhenNotFirstOfMonth()
    {
        var start = new DateTime(2025, 10, 21);
        var end = new DateTime(2027, 10, 20);

        Assert.True(TufeIncreasePolicy.IsPending(start, end, 0, new DateTime(2026, 10, 21), Anchored));
        Assert.False(TufeIncreasePolicy.IsPending(start, end, 0, new DateTime(2026, 10, 20), Anchored));
    }

    [Fact]
    public void IsPending_Calendar_FalseWhenNextMonthStartIsPastLeaseEnd()
    {
        var start = new DateTime(2025, 10, 21);
        var end = new DateTime(2026, 10, 31);

        Assert.False(TufeIncreasePolicy.IsPending(start, end, 0, new DateTime(2026, 10, 21), Calendar));
    }
}
