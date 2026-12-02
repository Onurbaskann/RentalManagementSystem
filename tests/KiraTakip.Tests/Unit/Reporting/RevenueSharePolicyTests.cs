using KiraTakip.Domain.Reporting;

namespace KiraTakip.Tests;

public class RevenueSharePolicyTests
{
    [Fact]
    public void Split_AnalysisExample_ShouldRoundFirstShareAndGiveRemainderToLast()
    {
        var shares = RevenueSharePolicy.Split(20000m, [32000m, 5000m]);

        Assert.Equal(new[] { 17297.30m, 2702.70m }, shares.ToArray());
        Assert.Equal(20000m, shares.Sum());
    }

    [Fact]
    public void Split_TinyAmountAcrossEqualWeights_ShouldNeverProduceNegativeShare()
    {
        var shares = RevenueSharePolicy.Split(0.02m, [1m, 1m, 1m, 1m]);

        Assert.All(shares, share => Assert.True(share >= 0m));
        Assert.Equal(0.02m, shares.Sum());
        Assert.Equal(new[] { 0.01m, 0.01m, 0m, 0m }, shares.ToArray());
    }

    [Fact]
    public void Split_SingleDetail_ShouldGetWholeAmount()
    {
        Assert.Equal(new[] { 123.45m }, RevenueSharePolicy.Split(123.45m, [10m]).ToArray());
    }

    [Fact]
    public void Split_ZeroWeightDetail_ShouldGetZeroAndTotalIsPreserved()
    {
        Assert.Equal(new[] { 50m, 0m, 50m }, RevenueSharePolicy.Split(100m, [50m, 0m, 50m]).ToArray());
        Assert.Equal(new[] { 0m, 100m, 0m }, RevenueSharePolicy.Split(100m, [0m, 50m, 0m]).ToArray());

        // Son detay sıfır ağırlıklıysa kalan yine ona düşer (toplam korunur).
        Assert.Equal(100m, RevenueSharePolicy.Split(100m, [50m, 50m, 0m]).Sum());
    }

    [Fact]
    public void Split_AllWeightsZero_ShouldGiveEverythingToLast()
    {
        Assert.Equal(new[] { 0m, 0m, 70m }, RevenueSharePolicy.Split(70m, [0m, 0m, 0m]).ToArray());
    }

    [Fact]
    public void Split_CodexExample_ShouldNeverExceedWeightOfAnyDetail()
    {
        var weights = new[] { 0.02m, 0.02m, 0.02m, 0.01m };
        var shares = RevenueSharePolicy.Split(0.05m, weights);

        Assert.Equal(new[] { 0.01m, 0.01m, 0.02m, 0.01m }, shares.ToArray());
        Assert.Equal(0.05m, shares.Sum());
    }

    [Theory]
    [InlineData(0.05, new[] { 0.02, 0.02, 0.02, 0.01 })]
    [InlineData(0.03, new[] { 0.01, 0.01, 0.01, 0.01 })]
    [InlineData(1.00, new[] { 0.40, 0.40, 0.40, 0.10 })]
    [InlineData(0.07, new[] { 0.05, 0.05, 0.05, 0.01, 0.01 })]
    [InlineData(10.01, new[] { 3.33, 3.33, 3.33, 0.02 })]
    [InlineData(0, new[] { 1.0, 2.0 })]
    public void Split_AmountWithinTotalWeight_ShouldKeepEverySharePositiveAndWithinWeight(double amountValue, double[] weightValues)
    {
        var amount = (decimal)amountValue;
        var weights = weightValues.Select(value => (decimal)value).ToArray();

        var shares = RevenueSharePolicy.Split(amount, weights);

        Assert.Equal(amount, shares.Sum());
        for (var i = 0; i < shares.Count; i++)
        {
            Assert.True(shares[i] >= 0m);
            Assert.True(shares[i] <= weights[i]);
        }
    }

    [Fact]
    public void Split_AmountEqualToTotalWeight_ShouldReturnWeights()
    {
        var weights = new[] { 0.02m, 0.02m, 0.02m, 0.01m };
        Assert.Equal(weights, RevenueSharePolicy.Split(0.07m, weights).ToArray());
        Assert.Equal(new[] { 32000m, 5000m }, RevenueSharePolicy.Split(37000m, [32000m, 5000m]).ToArray());
    }

    [Fact]
    public void Split_Overpayment_ShouldGiveExcessToLast()
    {
        // Tutar > Σağırlık (normalde olmaz): eski davranış, fazla son detaya düşer.
        var shares = RevenueSharePolicy.Split(100m, [10m, 10m, 10m]);

        Assert.Equal(100m, shares.Sum());
        Assert.Equal(new[] { 33.33m, 33.33m, 33.34m }, shares.ToArray());
    }

    [Fact]
    public void Split_NoDetails_ShouldReturnEmpty()
    {
        Assert.Empty(RevenueSharePolicy.Split(10m, []));
    }
}
