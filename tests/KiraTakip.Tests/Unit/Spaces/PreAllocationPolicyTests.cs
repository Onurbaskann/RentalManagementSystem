using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class PreAllocationPolicyTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0);

    [Theory]
    [InlineData(PreAllocationStatus.Active, 1, true)]
    [InlineData(PreAllocationStatus.Active, 0, false)]
    [InlineData(PreAllocationStatus.Active, -1, false)]
    [InlineData(PreAllocationStatus.Converted, 1, false)]
    [InlineData(PreAllocationStatus.Removed, 1, false)]
    [InlineData(PreAllocationStatus.Expired, 1, false)]
    [InlineData(PreAllocationStatus.Cancelled, 1, false)]
    public void IsActive_ShouldRequireActiveStatusAndFutureHold(PreAllocationStatus status, int tickOffset, bool expected)
        => Assert.Equal(expected, PreAllocationPolicy.IsActive(status, Now.AddTicks(tickOffset), Now));

    [Fact]
    public void GetCreateViolations_ValidInput_ShouldBeEmpty()
        => Assert.Empty(Violations());

    [Theory]
    [InlineData(false, SpaceUsage.Rentable, true, false, 1, PreAllocationViolation.SpaceInactive)]
    [InlineData(true, SpaceUsage.Reservable, true, false, 1, PreAllocationViolation.NotRentable)]
    [InlineData(true, SpaceUsage.NotRentable, true, false, 1, PreAllocationViolation.NotRentable)]
    [InlineData(true, SpaceUsage.Rentable, false, false, 1, PreAllocationViolation.NotPreAllocatable)]
    [InlineData(true, SpaceUsage.Rentable, true, true, 1, PreAllocationViolation.SpaceShared)]
    [InlineData(true, SpaceUsage.Rentable, true, false, 0, PreAllocationViolation.HoldUntilNotInFuture)]
    [InlineData(true, SpaceUsage.Rentable, true, false, -5, PreAllocationViolation.HoldUntilNotInFuture)]
    public void GetCreateViolations_ShouldReportEachViolation(bool active, SpaceUsage usage, bool preAllocatable, bool shared, int holdDays, PreAllocationViolation expected)
        => Assert.Equal([expected], Violations(active, usage, preAllocatable, shared, Now.AddDays(holdDays)));

    [Fact]
    public void GetCreateViolations_StartAfterEnd_ShouldReport()
        => Assert.Equal([PreAllocationViolation.StartAfterEnd], Violations(start: Now.AddDays(10), end: Now.AddDays(5)));

    [Fact]
    public void GetCreateViolations_StartEqualsEnd_ShouldBeValid()
        => Assert.Empty(Violations(start: Now, end: Now));

    [Fact]
    public void GetCreateViolations_MultipleProblems_ShouldReportAll()
        => Assert.Equal(
            [PreAllocationViolation.SpaceInactive, PreAllocationViolation.NotRentable, PreAllocationViolation.NotPreAllocatable,
             PreAllocationViolation.SpaceShared, PreAllocationViolation.HoldUntilNotInFuture, PreAllocationViolation.StartAfterEnd],
            Violations(false, SpaceUsage.NotRentable, false, true, Now, Now.AddDays(2), Now));

    [Theory]
    [InlineData(PreAllocationStatus.Active, 5, 10, true)]
    [InlineData(PreAllocationStatus.Active, 5, 0, false)]
    [InlineData(PreAllocationStatus.Active, 5, -1, false)]
    [InlineData(PreAllocationStatus.Active, 0, 10, false)]
    [InlineData(PreAllocationStatus.Expired, 5, 10, false)]
    [InlineData(PreAllocationStatus.Converted, 5, 10, false)]
    public void CanExtend_ShouldRequireActiveAndFutureNewHold(PreAllocationStatus status, int holdDays, int newHoldDays, bool expected)
        => Assert.Equal(expected, PreAllocationPolicy.CanExtend(status, Now.AddDays(holdDays), Now.AddDays(newHoldDays), Now));

    [Theory]
    [InlineData(PreAllocationStatus.Active, 5, true)]
    [InlineData(PreAllocationStatus.Active, 0, false)]
    [InlineData(PreAllocationStatus.Cancelled, 5, false)]
    [InlineData(PreAllocationStatus.Removed, 5, false)]
    public void CanCancel_ShouldRequireActive(PreAllocationStatus status, int holdDays, bool expected)
        => Assert.Equal(expected, PreAllocationPolicy.CanCancel(status, Now.AddDays(holdDays), Now));

    private static readonly DateTime DraftStart = new(2026, 7, 1);
    private static readonly DateTime DraftEnd = new(2026, 7, 31);

    private static (int Id, int SpaceId, DateTime StartDate, DateTime EndDate) Pre(
        int id, int spaceId, DateTime? start = null, DateTime? end = null)
        => (id, spaceId, start ?? DraftStart, end ?? DraftEnd);

    [Fact]
    public void PlanOnDraft_ShouldConvertOwnSpace_AndRemoveOthersIncludingAncestorAndDescendant()
    {
        var (toConvert, toRemove) = PreAllocationPolicy.PlanOnDraft(
            [3],
            DraftStart,
            DraftEnd,
            [Pre(10, 3), Pre(11, 2), Pre(12, 4), Pre(13, 9)]);

        Assert.Equal([10], toConvert);
        Assert.Equal([11, 12, 13], toRemove);
    }

    [Fact]
    public void PlanOnDraft_NoPreAllocations_ShouldBeEmpty()
    {
        var (toConvert, toRemove) = PreAllocationPolicy.PlanOnDraft([3], DraftStart, DraftEnd, []);

        Assert.Empty(toConvert);
        Assert.Empty(toRemove);
    }

    [Fact]
    public void PlanOnDraft_MultiSpaceDraft_ShouldConvertEachOwnSpace()
    {
        var (toConvert, toRemove) = PreAllocationPolicy.PlanOnDraft(
            [3, 4], DraftStart, DraftEnd, [Pre(10, 3), Pre(11, 4), Pre(12, 5)]);

        Assert.Equal([10, 11], toConvert);
        Assert.Equal([12], toRemove);
    }

    [Fact]
    public void PlanOnDraft_OwnSpaceNonIntersecting_ShouldBeLeftUntouched()
    {
        var (toConvert, toRemove) = PreAllocationPolicy.PlanOnDraft(
            [3],
            DraftStart,
            DraftEnd,
            [Pre(10, 3, new DateTime(2026, 8, 1), new DateTime(2026, 8, 10)),
             Pre(11, 3, new DateTime(2026, 6, 1), new DateTime(2026, 6, 30))]);

        Assert.Empty(toConvert);
        Assert.Empty(toRemove);
    }

    [Theory]
    [InlineData(2026, 6, 20, 2026, 7, 1)]
    [InlineData(2026, 7, 31, 2026, 8, 15)]
    [InlineData(2026, 7, 10, 2026, 7, 12)]
    [InlineData(2026, 6, 1, 2026, 9, 1)]
    public void PlanOnDraft_OwnSpaceIntersectingIncludingEndDays_ShouldConvert(
        int sy, int sm, int sd, int ey, int em, int ed)
    {
        var (toConvert, toRemove) = PreAllocationPolicy.PlanOnDraft(
            [3], DraftStart, DraftEnd, [Pre(10, 3, new DateTime(sy, sm, sd), new DateTime(ey, em, ed))]);

        Assert.Equal([10], toConvert);
        Assert.Empty(toRemove);
    }

    [Fact]
    public void PlanOnDraft_OtherSpaceIsRemovedRegardlessOfDates()
    {
        var (toConvert, toRemove) = PreAllocationPolicy.PlanOnDraft(
            [3],
            DraftStart,
            DraftEnd,
            [Pre(10, 4, new DateTime(2027, 1, 1), new DateTime(2027, 1, 5))]);

        Assert.Empty(toConvert);
        Assert.Equal([10], toRemove);
    }

    private static IReadOnlyList<PreAllocationViolation> Violations(
        bool active = true,
        SpaceUsage usage = SpaceUsage.Rentable,
        bool preAllocatable = true,
        bool shared = false,
        DateTime? holdUntil = null,
        DateTime? start = null,
        DateTime? end = null)
        => PreAllocationPolicy.GetCreateViolations(
            active, usage, preAllocatable, shared, Now,
            holdUntil ?? Now.AddDays(1),
            start ?? Now.AddDays(10),
            end ?? Now.AddDays(20));
}
