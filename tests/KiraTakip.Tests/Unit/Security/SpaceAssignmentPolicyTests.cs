using KiraTakip.Models.Dtos;
using KiraTakip.Services.Identity;

namespace KiraTakip.Tests;

public class SpaceAssignmentPolicyTests
{
    private static SpaceAccessScope Narrow(params string[] roots) => new(false, roots);
    private static SpaceAccessScope Global() => new(true, []);

    [Fact]
    public void IsWithin_TargetIsDescendantOfActorRoot_ReturnsTrue()
        => Assert.True(SpaceAssignmentPolicy.IsWithin(Narrow("/1/"), Narrow("/1/5/")));

    [Fact]
    public void IsWithin_TargetIsSameAsActorRoot_ReturnsTrue()
        => Assert.True(SpaceAssignmentPolicy.IsWithin(Narrow("/1/5/"), Narrow("/1/5/")));

    [Fact]
    public void IsWithin_TargetIsAncestorOfActorRoot_ReturnsFalse()
        => Assert.False(SpaceAssignmentPolicy.IsWithin(Narrow("/1/5/"), Narrow("/1/")));

    [Fact]
    public void IsWithin_TargetIsSiblingOfActorRoot_ReturnsFalse()
        => Assert.False(SpaceAssignmentPolicy.IsWithin(Narrow("/1/5/"), Narrow("/1/6/")));

    [Fact]
    public void IsWithin_NumericPrefixOfActorRoot_IsNotTreatedAsDescendant()
    {
        Assert.False(SpaceAssignmentPolicy.IsWithin(Narrow("/5/"), Narrow("/50/")));
        Assert.False(SpaceAssignmentPolicy.IsWithin(Narrow("/5/"), Narrow("/50/7/")));
        Assert.True(SpaceAssignmentPolicy.IsWithin(Narrow("/50/"), Narrow("/50/7/")));
    }

    [Fact]
    public void IsWithin_DuplicateActorRoots_BehavesAsSingleRoot()
    {
        Assert.True(SpaceAssignmentPolicy.IsWithin(Narrow("/1/", "/1/"), Narrow("/1/2/")));
        Assert.False(SpaceAssignmentPolicy.IsWithin(Narrow("/1/", "/1/"), Narrow("/2/")));
    }

    [Fact]
    public void IsWithin_DuplicateTargetRoots_BehavesAsSingleRoot()
        => Assert.True(SpaceAssignmentPolicy.IsWithin(Narrow("/1/"), Narrow("/1/2/", "/1/2/")));

    [Fact]
    public void IsWithin_SemanticallySameScopeWrittenDifferently_ReturnsTrueBothWays()
    {
        var ancestorOnly = Narrow("/1/");
        var ancestorWithChild = Narrow("/1/", "/1/2/");

        Assert.True(SpaceAssignmentPolicy.IsWithin(ancestorOnly, ancestorWithChild));
        Assert.True(SpaceAssignmentPolicy.IsWithin(ancestorWithChild, ancestorOnly));
    }

    [Fact]
    public void IsWithin_RootPathWithoutTrailingSlash_IsNormalized()
        => Assert.True(SpaceAssignmentPolicy.IsWithin(Narrow("/1"), Narrow("/1/2/")));

    [Fact]
    public void IsWithin_NarrowActorAndGlobalTarget_ReturnsFalse()
        => Assert.False(SpaceAssignmentPolicy.IsWithin(Narrow("/1/"), Global()));

    [Fact]
    public void IsWithin_TargetBroaderThanActor_ReturnsFalse()
        => Assert.False(SpaceAssignmentPolicy.IsWithin(Narrow("/1/5/"), Narrow("/1/5/", "/1/")));

    [Fact]
    public void IsWithin_TargetPartiallyOutsideActorScope_ReturnsFalse()
        => Assert.False(SpaceAssignmentPolicy.IsWithin(Narrow("/1/"), Narrow("/1/2/", "/2/")));

    [Fact]
    public void IsWithin_GlobalActor_ReturnsTrueForAnyTarget()
    {
        Assert.True(SpaceAssignmentPolicy.IsWithin(Global(), Global()));
        Assert.True(SpaceAssignmentPolicy.IsWithin(Global(), Narrow("/9/")));
    }

    [Fact]
    public void GetPreservedIds_KeepsOldIdsOutsideActorScopeAndUnresolvablePaths()
    {
        var actor = Narrow("/1/");
        var pathById = new Dictionary<int, string> { [10] = "/1/2/", [20] = "/2/" };

        var preserved = SpaceAssignmentPolicy.GetPreservedIds(actor, [10, 20, 30], pathById);

        Assert.Equal(new HashSet<int> { 20, 30 }, preserved);
    }

    [Fact]
    public void GetPreservedIds_NumericPrefixOutsideScope_IsPreserved()
    {
        var actor = Narrow("/5/");
        var pathById = new Dictionary<int, string> { [1] = "/5/7/", [2] = "/50/" };

        var preserved = SpaceAssignmentPolicy.GetPreservedIds(actor, [1, 2], pathById);

        Assert.Equal(new HashSet<int> { 2 }, preserved);
    }

    [Fact]
    public void GetPreservedIds_AllInsideActorScope_ReturnsEmpty()
    {
        var pathById = new Dictionary<int, string> { [1] = "/1/2/", [2] = "/1/3/" };

        Assert.Empty(SpaceAssignmentPolicy.GetPreservedIds(Narrow("/1/"), [1, 2], pathById));
    }

    [Fact]
    public void GetPreservedIds_GlobalActor_ReturnsEmpty()
    {
        var pathById = new Dictionary<int, string> { [1] = "/2/" };

        Assert.Empty(SpaceAssignmentPolicy.GetPreservedIds(Global(), [1, 99], pathById));
    }
}
