using KiraTakip.Domain.Spaces;

namespace KiraTakip.Tests;

public class SpaceTreePolicyCoveringTests
{
    [Fact]
    public void GetCoveringIds_AncestorOption_CoversDescendantArea()
    {
        var covering = SpaceTreePolicy.GetCoveringIds("/1/2/3/", new HashSet<int> { 2, 3 });

        Assert.Equal(new[] { 2, 3 }, covering.Order());
    }

    [Fact]
    public void GetCoveringIds_OnlyAncestorOption_ReturnsAncestorForEachDescendantAndNothingForSibling()
    {
        var options = new HashSet<int> { 2 };

        Assert.Equal(new[] { 2 }, SpaceTreePolicy.GetCoveringIds("/1/2/3/", options));
        Assert.Equal(new[] { 2 }, SpaceTreePolicy.GetCoveringIds("/1/2/", options));
        Assert.Empty(SpaceTreePolicy.GetCoveringIds("/1/5/6/", options));
    }
}
