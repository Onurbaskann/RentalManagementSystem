using KiraTakip.Domain.Payments;

namespace KiraTakip.Tests;

public class PaymentStoreUniquenessPolicyTests
{
    private const string Root = "/1/";
    private const string A = "/1/2/";
    private const string B = "/1/3/";
    private const string ADeep = "/1/2/4/";

    private static PaymentRoutingRecord Record(string? path, int store) => new(path, store);

    [Fact]
    public void Resolve_ShouldPreferSelfThenDeepestAncestorThenGeneral()
    {
        var records = new[] { Record(null, 9), Record(Root, 1), Record(A, 2) };

        Assert.Equal(2, PaymentRoutingResolutionPolicy.Resolve(A, records));
        Assert.Equal(2, PaymentRoutingResolutionPolicy.Resolve(ADeep, records));
        Assert.Equal(1, PaymentRoutingResolutionPolicy.Resolve(B, records));
        Assert.Equal(9, PaymentRoutingResolutionPolicy.Resolve("/7/", records));
    }

    [Fact]
    public void Resolve_ShouldReturnNullWhenNoRecordMatches()
    {
        Assert.Null(PaymentRoutingResolutionPolicy.Resolve(A, [Record(B, 1)]));
        Assert.Null(PaymentRoutingResolutionPolicy.Resolve(A, []));
    }

    [Fact]
    public void Resolve_ShouldNotTreatSiblingPrefixAsAncestor()
    {
        Assert.Null(PaymentRoutingResolutionPolicy.Resolve("/1/20/", [Record("/1/2/", 1)]));
    }

    [Fact]
    public void GetStores_ShouldIncludeNullForUnroutedAreas()
    {
        var stores = PaymentStoreUniquenessPolicy.GetStores([A, B], [Record(A, 1)]);

        Assert.Equal(2, stores.Count);
        Assert.Contains(null, stores);
    }

    [Fact]
    public void ShouldReject_ThirdStoreWhileAlreadySplit()
    {
        PaymentRoutingRecord[] before = [Record(A, 1), Record(B, 2)];
        PaymentRoutingRecord[] after = [Record(A, 1), Record(B, 3)];

        Assert.True(PaymentStoreUniquenessPolicy.ShouldReject([A, B], before, after));
    }

    [Fact]
    public void ShouldAccept_ChangeThatReducesDistinctStores()
    {
        PaymentRoutingRecord[] before = [Record(A, 1), Record(B, 2)];
        PaymentRoutingRecord[] after = [Record(A, 1), Record(B, 1)];

        Assert.False(PaymentStoreUniquenessPolicy.ShouldReject([A, B], before, after));
    }

    [Fact]
    public void ShouldReject_RoutingOnlyOneOfTwoUnroutedAreas()
    {
        Assert.True(PaymentStoreUniquenessPolicy.ShouldReject([A, B], [], [Record(A, 1)]));
    }

    [Fact]
    public void ShouldAccept_ChangeHiddenByNearerOverride()
    {
        PaymentRoutingRecord[] before = [Record(A, 1), Record(B, 2)];
        PaymentRoutingRecord[] after = [Record(A, 1), Record(B, 2), Record(null, 5)];

        Assert.False(PaymentStoreUniquenessPolicy.ShouldReject([A, B], before, after));
    }

    [Fact]
    public void ShouldAccept_SingleChargedArea()
    {
        Assert.False(PaymentStoreUniquenessPolicy.ShouldReject([A], [], [Record(A, 1)]));
    }

    [Fact]
    public void ShouldReject_GeneralRecordThatSplitsOverriddenArea()
    {
        Assert.True(PaymentStoreUniquenessPolicy.ShouldReject([A, B], [Record(A, 2)], [Record(A, 2), Record(null, 1)]));
    }
}
