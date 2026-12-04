using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class SpaceOccupancyPolicyStateTests
{
    private const string Root = "/1/";
    private const string Kat1 = "/1/2/";
    private const string Ofis101 = "/1/2/3/";
    private const string Ofis102 = "/1/2/4/";
    private const string Ofis101Alt = "/1/2/3/8/";
    private const string AcikOfis = "/1/2/5/";
    private const string Masa1 = "/1/2/5/6/";
    private const string Masa2 = "/1/2/5/7/";

    private static readonly DateTime Today = new(2026, 12, 2);
    private static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0);

    private static (int Id, string Path, SpaceUsage Usage, bool IsActive) Node(
        string path, SpaceUsage usage = SpaceUsage.Rentable, bool isActive = true)
        => (IdOf(path), path, usage, isActive);

    private static int IdOf(string path) => int.Parse(path.TrimEnd('/').Split('/').Last());

    private static OccupancyRecord Lease(string path, DateTime? from = null, DateTime? to = null, int leaseId = 1)
        => new(OccupancyKind.Lease, leaseId, IdOf(path), path, 1, null,
            from ?? Today.AddDays(-30), to ?? Today.AddDays(30));

    private static OccupancyRecord Pre(string path, int id = 1)
        => new(OccupancyKind.PreAllocation, id, IdOf(path), path, 1, null, Today.AddDays(10), Today.AddDays(40));

    private static IReadOnlyDictionary<int, SpaceOccupancyState> States(
        IReadOnlyList<(int Id, string Path, SpaceUsage Usage, bool IsActive)> nodes,
        params OccupancyRecord[] records)
        => SpaceOccupancyPolicy.DetermineStates(nodes, records, Today, Now);

    private static SpaceOccupancyState StateOf(
        IReadOnlyDictionary<int, SpaceOccupancyState> states, string path) => states[IdOf(path)];

    private static List<(int Id, string Path, SpaceUsage Usage, bool IsActive)> Kat1Tree() =>
    [
        Node(Root), Node(Kat1), Node(Ofis101), Node(Ofis102), Node(AcikOfis), Node(Masa1), Node(Masa2)
    ];

    [Fact]
    public void Kat1Scenario_ShouldMatchAnalysisTable()
    {
        var states = States(Kat1Tree(), Pre(Ofis101), Lease(Masa1));

        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, StateOf(states, Root));
        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, StateOf(states, Kat1));
        Assert.Equal(SpaceOccupancyState.PreAllocated, StateOf(states, Ofis101));
        Assert.Equal(SpaceOccupancyState.Empty, StateOf(states, Ofis102));
        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, StateOf(states, AcikOfis));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Masa1));
        Assert.Equal(SpaceOccupancyState.Empty, StateOf(states, Masa2));
    }

    [Fact]
    public void DetermineState_ShouldMatchDictionaryResult()
    {
        var nodes = Kat1Tree();

        var state = SpaceOccupancyPolicy.DetermineState(IdOf(Masa1), nodes, [Lease(Masa1)], Today, Now);

        Assert.Equal(SpaceOccupancyState.Occupied, state);
    }

    [Fact]
    public void LeaseOnAncestor_ShouldOccupyWholeSubtree()
    {
        var states = States(Kat1Tree(), Lease(Kat1));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Kat1));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Ofis102));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Masa2));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Root));
    }

    [Fact]
    public void Priority_LeaseBeatsPreAllocationOnSameNode()
    {
        var states = States(Kat1Tree(), Lease(Ofis101), Pre(Ofis101));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Ofis101));
    }

    [Fact]
    public void Priority_LeaseOnAncestorBeatsPreAllocationOnDescendant()
    {
        var states = States(Kat1Tree(), Lease(Kat1), Pre(Ofis101));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Ofis101));
    }

    [Fact]
    public void Priority_PreAllocationOnSelfBeatsLeaseOnDescendant()
    {
        var states = States(Kat1Tree(), Pre(AcikOfis), Lease(Masa1));

        Assert.Equal(SpaceOccupancyState.PreAllocated, StateOf(states, AcikOfis));
        Assert.Equal(SpaceOccupancyState.PreAllocated, StateOf(states, Masa2));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Masa1));
    }

    [Fact]
    public void AllRentableDescendantsOccupied_ShouldOccupyParent()
    {
        var states = States(Kat1Tree(), Lease(Masa1), Lease(Masa2, leaseId: 2));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, AcikOfis));
        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, StateOf(states, Kat1));
    }

    [Fact]
    public void AllRentableDescendantsOccupied_ShouldOccupyParentRecursively()
    {
        var states = States(
            Kat1Tree(),
            Lease(Ofis101, leaseId: 1), Lease(Ofis102, leaseId: 2), Lease(Masa1, leaseId: 3), Lease(Masa2, leaseId: 4));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, AcikOfis));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Kat1));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Root));
    }

    [Fact]
    public void NonRentableDescendant_ShouldNotBlockOccupiedParent()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)>
        {
            Node(Kat1), Node(Ofis101), Node(Ofis102, SpaceUsage.Reservable)
        };

        var states = States(nodes, Lease(Ofis101));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Kat1));
    }

    [Fact]
    public void ParentWithoutRentableDescendants_ShouldNotBecomeOccupied()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)>
        {
            Node(Kat1), Node(Ofis101, SpaceUsage.Reservable), Node(Ofis102, SpaceUsage.Reservable)
        };

        var states = States(nodes, Lease(Ofis101));

        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, StateOf(states, Kat1));
    }

    [Fact]
    public void ParentWithoutRentableDescendantsAndRecords_ShouldBeEmpty()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)>
        {
            Node(Kat1), Node(Ofis101, SpaceUsage.Reservable)
        };

        var states = States(nodes);

        Assert.Equal(SpaceOccupancyState.Empty, StateOf(states, Kat1));
    }

    [Fact]
    public void AllDescendantsPreAllocated_ShouldBePartiallyOccupied()
    {
        var states = States(Kat1Tree(), Pre(Masa1, 1), Pre(Masa2, 2));

        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, StateOf(states, AcikOfis));
    }

    [Fact]
    public void OccupiedAndPreAllocatedDescendants_ShouldBePartiallyOccupied()
    {
        var states = States(Kat1Tree(), Lease(Masa1), Pre(Masa2));

        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, StateOf(states, AcikOfis));
    }

    [Fact]
    public void InactiveDescendant_ShouldNotCountAsRentableForOccupiedParent()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)>
        {
            Node(AcikOfis), Node(Masa1), Node(Masa2, isActive: false)
        };

        var states = States(nodes, Lease(Masa1));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, AcikOfis));
    }

    [Fact]
    public void InactiveDescendantWithoutRecords_ShouldNotMakeParentPartiallyOccupied()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)>
        {
            Node(AcikOfis), Node(Masa1, isActive: false)
        };

        var states = States(nodes);

        Assert.Equal(SpaceOccupancyState.Empty, StateOf(states, AcikOfis));
    }

    [Fact]
    public void RentableParentWithRentableChild_ShouldFollowChildState()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)> { Node(Ofis101), Node(Ofis101Alt) };

        var occupied = States(nodes, Lease(Ofis101Alt));
        var empty = States(nodes);

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(occupied, Ofis101));
        Assert.Equal(SpaceOccupancyState.Empty, StateOf(empty, Ofis101));
    }

    [Fact]
    public void MultiAreaLease_ShouldOccupyBothAreas()
    {
        var states = States(Kat1Tree(), Lease(Masa2), Lease(Ofis102));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Masa2));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Ofis102));
        Assert.Equal(SpaceOccupancyState.Empty, StateOf(states, Masa1));
    }

    [Fact]
    public void RecordOutsideNodeList_ShouldAffectVisibleNodes()
    {
        var visible = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)>
        {
            Node(Kat1), Node(Ofis101)
        };

        var states = States(visible, Lease(Root));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Kat1));
        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Ofis101));
    }

    [Fact]
    public void SiblingPrefixPath_ShouldNotBeTreatedAsAncestor()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)> { Node("/5/"), Node("/50/") };

        var states = States(nodes, Lease("/5/"));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, "/5/"));
        Assert.Equal(SpaceOccupancyState.Empty, StateOf(states, "/50/"));
    }

    [Fact]
    public void LeaseEndDay_ShouldBeInclusive_AndNextDayEmpty()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)> { Node(Ofis101) };

        var onEndDay = States(nodes, Lease(Ofis101, to: Today));
        var dayAfter = SpaceOccupancyPolicy.DetermineStates(nodes, [Lease(Ofis101, to: Today)], Today.AddDays(1), Now.AddDays(1));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(onEndDay, Ofis101));
        Assert.Equal(SpaceOccupancyState.Empty, StateOf(dayAfter, Ofis101));
    }

    [Fact]
    public void LeaseStartDay_ShouldBeInclusive_AndFutureLeaseEmpty()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)> { Node(Ofis101) };

        var startsToday = States(nodes, Lease(Ofis101, from: Today));
        var startsTomorrow = States(nodes, Lease(Ofis101, from: Today.AddDays(1)));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(startsToday, Ofis101));
        Assert.Equal(SpaceOccupancyState.Empty, StateOf(startsTomorrow, Ofis101));
    }

    [Theory]
    [InlineData(LeaseStatus.Active)]
    [InlineData(LeaseStatus.Draft)]
    [InlineData(LeaseStatus.RevisionRequested)]
    [InlineData(LeaseStatus.Ended)]
    public void HoldingStatuses_ShouldOccupyWithinRange(LeaseStatus status)
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)> { Node(Ofis101) };
        var (from, to) = SpaceOccupancyPolicy.LeaseHoldRange(status, Today.AddDays(-5), Today.AddDays(5), null)!.Value;

        var states = States(nodes, Lease(Ofis101, from, to));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(states, Ofis101));
    }

    [Fact]
    public void TerminatedLease_ShouldOccupyThroughTerminationDay_AndEmptyAfter()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)> { Node(Ofis101) };
        var (from, to) = SpaceOccupancyPolicy.LeaseHoldRange(
            LeaseStatus.Terminated, Today.AddDays(-30), Today.AddDays(60), Today)!.Value;

        var onTerminationDay = States(nodes, Lease(Ofis101, from, to));
        var dayAfter = SpaceOccupancyPolicy.DetermineStates(
            nodes, [Lease(Ofis101, from, to)], Today.AddDays(1), Now.AddDays(1));

        Assert.Equal(SpaceOccupancyState.Occupied, StateOf(onTerminationDay, Ofis101));
        Assert.Equal(SpaceOccupancyState.Empty, StateOf(dayAfter, Ofis101));
    }

    [Fact]
    public void PreAllocationRecord_ShouldIgnorePeriodOutsideToday()
    {
        var nodes = new List<(int Id, string Path, SpaceUsage Usage, bool IsActive)> { Node(Ofis101) };

        var states = States(nodes, Pre(Ofis101));

        Assert.Equal(SpaceOccupancyState.PreAllocated, StateOf(states, Ofis101));
    }

    [Fact]
    public void NoRecords_ShouldBeEmptyEverywhere()
    {
        var states = States(Kat1Tree());

        Assert.All(states.Values, s => Assert.Equal(SpaceOccupancyState.Empty, s));
        Assert.Equal(7, states.Count);
    }

    private static int[] CountedIds(params (string Path, SpaceUsage Usage, bool IsActive)[] specs)
    {
        var nodes = specs.Select(s => (Id: IdOf(s.Path), ParentId: ParentIdOf(s.Path), s.Usage, s.IsActive)).ToList();
        var withDescendant = SpaceOccupancyPolicy.GetIdsWithActiveRentableDescendant(nodes);
        return nodes
            .Where(n => SpaceOccupancyPolicy.IsCountedRentableUnit(n.IsActive, n.Usage, withDescendant.Contains(n.Id)))
            .Select(n => n.Id)
            .Order()
            .ToArray();
    }

    private static int? ParentIdOf(string path)
    {
        var ids = path.Trim('/').Split('/');
        return ids.Length < 2 ? null : int.Parse(ids[^2]);
    }

    [Fact]
    public void Counted_RentableFloorWithOnlyNotRentableOrInactiveChildren_CountsFloor()
    {
        var counted = CountedIds(
            ("/1/", SpaceUsage.NotRentable, true),
            ("/1/2/", SpaceUsage.Rentable, true),
            ("/1/2/3/", SpaceUsage.NotRentable, true),
            ("/1/2/4/", SpaceUsage.Rentable, false));

        Assert.Equal([2], counted);
    }

    [Fact]
    public void Counted_RentableBuildingOverNotRentableFloor_CountsOnlyOffices()
    {
        var counted = CountedIds(
            ("/1/", SpaceUsage.Rentable, true),
            ("/1/2/", SpaceUsage.NotRentable, true),
            ("/1/2/3/", SpaceUsage.Rentable, true),
            ("/1/2/4/", SpaceUsage.Rentable, true));

        Assert.Equal([3, 4], counted);
    }

    [Fact]
    public void Counted_DeepRentableChain_CountsOnlyDeepestUnits()
    {
        var counted = CountedIds(
            ("/1/", SpaceUsage.Rentable, true),
            ("/1/2/", SpaceUsage.Rentable, true),
            ("/1/2/3/", SpaceUsage.Rentable, true),
            ("/1/2/3/4/", SpaceUsage.Rentable, true),
            ("/1/2/3/5/", SpaceUsage.Rentable, true));

        Assert.Equal([4, 5], counted);
    }

    [Fact]
    public void Counted_RentableLeaf_IsCounted()
        => Assert.Equal([1], CountedIds(("/1/", SpaceUsage.Rentable, true)));

    [Fact]
    public void Counted_InactiveMiddleNodeWithActiveRentableGrandchild_ExcludesAncestors()
    {
        var counted = CountedIds(
            ("/1/", SpaceUsage.Rentable, true),
            ("/1/2/", SpaceUsage.Rentable, false),
            ("/1/2/3/", SpaceUsage.Rentable, true));

        Assert.Equal([3], counted);
    }
}
