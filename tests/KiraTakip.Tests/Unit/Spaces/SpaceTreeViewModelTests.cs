using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Tests.Unit.Spaces;

public class SpaceTreeViewModelTests
{
    private static SpaceTreeNodeDto Node(
        int id, string name, SpaceOccupancyState state = SpaceOccupancyState.Empty, bool active = true,
        SpaceUsage usage = SpaceUsage.Rentable, decimal area = 10m)
        => new() { Id = id, Name = name, Code = $"K{id}", Area = area, IsActive = active, Usage = usage, OccupancyState = state };

    private static SpaceTreeNodeDto BuildTree()
    {
        var root = Node(1, "Bina", SpaceOccupancyState.PartiallyOccupied, area: 100m);
        var floor = Node(2, "Kat", SpaceOccupancyState.PartiallyOccupied, area: 60m);
        var office = Node(3, "Ofis", SpaceOccupancyState.Occupied);
        var passive = Node(4, "Pasif", active: false);
        var common = Node(5, "Ortak", usage: SpaceUsage.NotRentable);
        var desk = Node(6, "Masa", SpaceOccupancyState.PreAllocated);
        floor.Children.Add(office);
        floor.Children.Add(desk);
        root.Children.Add(floor);
        root.Children.Add(passive);
        root.Children.Add(common);
        return root;
    }

    private static SpaceTreeViewModel ModelFor(SpaceTreeNodeDto root, SpaceTreeNodeDto selected)
        => new() { Tree = root, SelectedNode = selected };

    [Fact]
    public void Occupancy_CountsOnlyActiveRentableLeaves()
    {
        var root = BuildTree();

        var occupancy = ModelFor(root, root).Occupancy;

        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, occupancy.State);
        Assert.Equal(0, occupancy.Empty);
        Assert.Equal(1, occupancy.PreAllocated);
        Assert.Equal(1, occupancy.Occupied);
        Assert.Equal(2, occupancy.RentableCount);
    }

    [Fact]
    public void Occupancy_RentableNodeWithOnlyNotRentableChildren_CountsItself()
    {
        var root = Node(1, "Bina", usage: SpaceUsage.NotRentable);
        var floor = Node(2, "Kat", SpaceOccupancyState.Occupied);
        var hall = Node(3, "Koridor", usage: SpaceUsage.NotRentable);
        floor.Children.Add(hall);
        root.Children.Add(floor);

        var occupancy = ModelFor(root, root).Occupancy;

        Assert.Equal(1, occupancy.RentableCount);
        Assert.Equal(1, occupancy.Occupied);
    }

    [Fact]
    public void Occupancy_OfRentableLeaf_CountsItself()
    {
        var root = BuildTree();
        var leaf = root.Children[0].Children[0];

        Assert.Equal(1, ModelFor(root, leaf).Occupancy.Occupied);
    }

    [Fact]
    public void ChildrenArea_SumsOnlyDirectChildren()
    {
        var root = BuildTree();

        Assert.Equal(80m, ModelFor(root, root).ChildrenArea);
    }

    [Fact]
    public void Descendants_CarryParentPathLabelRelativeToSelectedNode()
    {
        var root = BuildTree();

        var rows = ModelFor(root, root).Descendants;

        Assert.Equal(new[] { "Kat", "Ofis", "Masa", "Pasif", "Ortak" }, rows.Select(r => r.Node.Name));
        Assert.Equal(new[] { "", "Kat", "Kat", "", "" }, rows.Select(r => r.PathLabel));
    }

    [Fact]
    public void FindPath_ReturnsRootToNodeOrNull()
    {
        var root = BuildTree();

        Assert.Equal(new[] { 1, 2, 6 }, SpaceTreeNodes.FindPath(root, 6)!.Select(n => n.Id));
        Assert.Null(SpaceTreeNodes.FindPath(root, 99));
    }
}
