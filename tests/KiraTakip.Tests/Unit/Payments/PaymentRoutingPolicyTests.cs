using KiraTakip.Domain.Payments;

namespace KiraTakip.Tests;

public class PaymentRoutingPolicyTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData(2, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void HasValidScopeSelection_ShouldMatchSpaceIdentifier(
        int? spaceId,
        bool expected)
        => Assert.Equal(
            expected,
            PaymentRoutingPolicy.HasValidScopeSelection(spaceId));

    [Theory]
    [InlineData(null, false)]
    [InlineData(2, true)]
    public void CanDeactivateOverride_ShouldRejectGeneralRouting(
        int? spaceId,
        bool expected)
        => Assert.Equal(
            expected,
            PaymentRoutingPolicy.CanDeactivateOverride(spaceId));
}
