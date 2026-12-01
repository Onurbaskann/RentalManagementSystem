using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class SpaceOccupancyPolicyTests
{
    private const string Kat1 = "/1/2/";
    private const string Ofis101 = "/1/2/3/";
    private const string Ofis102 = "/1/2/4/";

    private static readonly DateTime D1 = new(2026, 1, 1);
    private static readonly DateTime D10 = new(2026, 1, 10);

    private static OccupancyRecord Lease(int id, string path, int tenant = 1, int? group = null, DateTime? from = null, DateTime? to = null)
        => new(OccupancyKind.Lease, id, 100 + id, path, tenant, group, from ?? D1, to ?? D10);

    private static OccupancyRecord Pre(int id, string path, int tenant = 1)
        => new(OccupancyKind.PreAllocation, id, 200 + id, path, tenant, null, D1, D10);

    private static IReadOnlyList<OccupancyRecord> Blockers(string targetPath, IEnumerable<OccupancyRecord> records, OccupancyExclusions? ex = null)
        => SpaceOccupancyPolicy.GetBlockers((0, targetPath), D1, D10, records, ex ?? OccupancyExclusions.None);

    [Theory]
    [InlineData(Kat1, Ofis101, true)]
    [InlineData(Kat1, Ofis102, true)]
    [InlineData(Ofis101, Ofis101, true)]
    [InlineData(Ofis101, Kat1, true)]
    [InlineData(Ofis102, Ofis101, false)]
    [InlineData("/5/", "/50/", false)]
    [InlineData("/50/", "/5/", false)]
    [InlineData("/5/", "/5/6/", true)]
    public void GetBlockers_ShouldMatchSelfAncestorAndDescendantOnly(string targetPath, string recordPath, bool blocked)
    {
        var result = Blockers(targetPath, [Lease(1, recordPath)]);

        Assert.Equal(blocked, result.Count == 1);
    }

    [Fact]
    public void GetBlockers_Kat1Scenario()
    {
        var lease101 = Lease(1, Ofis101);
        Assert.Single(Blockers(Kat1, [lease101]));
        Assert.Empty(Blockers(Ofis102, [lease101]));
        Assert.Single(Blockers(Ofis101, [Lease(2, Kat1)]));
    }

    [Theory]
    [InlineData("2026-01-10", "2026-01-20", true)]
    [InlineData("2026-01-11", "2026-01-20", false)]
    [InlineData("2025-12-01", "2026-01-01", true)]
    [InlineData("2025-12-01", "2025-12-31", false)]
    [InlineData("2026-01-03", "2026-01-04", true)]
    public void GetBlockers_ShouldTreatDayEndsAsInclusive(string from, string to, bool blocked)
    {
        var result = SpaceOccupancyPolicy.GetBlockers(
            (1, Ofis101), DateTime.Parse(from), DateTime.Parse(to), [Lease(1, Ofis101)], OccupancyExclusions.None);

        Assert.Equal(blocked, result.Count == 1);
    }

    [Theory]
    [InlineData(LeaseStatus.Active, true, "2026-01-01", "2026-12-31")]
    [InlineData(LeaseStatus.Draft, true, "2026-01-01", "2026-12-31")]
    [InlineData(LeaseStatus.RevisionRequested, true, "2026-01-01", "2026-12-31")]
    [InlineData(LeaseStatus.Ended, true, "2026-01-01", "2026-12-31")]
    public void LeaseHoldRange_ShouldUseStartAndEnd(LeaseStatus status, bool hasRange, string from, string to)
    {
        var range = SpaceOccupancyPolicy.LeaseHoldRange(status, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), new DateTime(2026, 6, 1));

        Assert.Equal(hasRange, range.HasValue);
        Assert.Equal(DateTime.Parse(from), range!.Value.From);
        Assert.Equal(DateTime.Parse(to), range.Value.To);
    }

    [Fact]
    public void LeaseHoldRange_Terminated_ShouldEndAtTerminationDate()
    {
        var range = SpaceOccupancyPolicy.LeaseHoldRange(LeaseStatus.Terminated, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), new DateTime(2026, 6, 1, 14, 0, 0));

        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 6, 1)), range);
    }

    [Fact]
    public void LeaseHoldRange_Terminated_WithoutTerminationDate_ShouldUseEnd()
    {
        var range = SpaceOccupancyPolicy.LeaseHoldRange(LeaseStatus.Terminated, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), null);

        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 12, 31)), range);
    }

    [Fact]
    public void LeaseHoldRange_UnknownStatus_ShouldBeNull()
        => Assert.Null(SpaceOccupancyPolicy.LeaseHoldRange((LeaseStatus)99, D1, D10, null));

    [Fact]
    public void GetBlockers_SameGroup_ShouldNotBlock_DifferentGroup_ShouldBlock()
    {
        var records = new[] { Lease(1, Ofis101, tenant: 1, group: 7), Lease(2, Ofis101, tenant: 2, group: 8) };

        var result = Blockers(Ofis101, records, new OccupancyExclusions(LeaseGroupId: 7));

        Assert.Equal([2], result.Select(r => r.Id));
    }

    [Fact]
    public void GetBlockers_SameTenantLease_ShouldStillBlock()
        => Assert.Single(Blockers(Ofis101, [Lease(1, Ofis101, tenant: 5)]));

    [Fact]
    public void GetBlockers_ExcludedLeaseId_ShouldNotBlock()
        => Assert.Empty(Blockers(Ofis101, [Lease(1, Ofis101)], new OccupancyExclusions(LeaseId: 1)));

    [Fact]
    public void GetBlockers_ExcludedPreAllocation_ShouldNotBlock_OthersShould()
    {
        var records = new[] { Pre(1, Ofis101), Pre(2, Kat1), Lease(1, Ofis102) };

        var result = Blockers(Kat1, records, new OccupancyExclusions(PreAllocationIds: [1]));

        Assert.Equal([2, 1], result.Select(r => r.Id));
    }

    [Fact]
    public void GetBlockers_PreAllocationIdDoesNotExcludeLeaseWithSameId()
    {
        var result = Blockers(Ofis101, [Lease(1, Ofis101)], new OccupancyExclusions(PreAllocationIds: [1]));

        Assert.Single(result);
    }
}
