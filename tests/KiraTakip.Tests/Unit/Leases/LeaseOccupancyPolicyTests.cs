using KiraTakip.Domain.Leases;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class LeaseOccupancyPolicyTests
{
    [Fact]
    public void DetermineStatus_ShouldReturnVacant_WhenNoActiveLease()
    {
        var status = LeaseOccupancyPolicy.DetermineStatus(
            hasActiveLease: false,
            remainingDays: 100,
            expiringSoonThresholdDays: 30);

        Assert.Equal(OccupancyStatus.Vacant, status);
    }

    [Theory]
    [InlineData(10, 30, OccupancyStatus.ExpiringSoon)]
    [InlineData(30, 30, OccupancyStatus.ExpiringSoon)]
    [InlineData(0, 30, OccupancyStatus.ExpiringSoon)]
    [InlineData(-5, 30, OccupancyStatus.ExpiringSoon)]
    [InlineData(31, 30, OccupancyStatus.Leased)]
    [InlineData(100, 30, OccupancyStatus.Leased)]
    public void DetermineStatus_ShouldReturnExpiringSoonOrLeased_BasedOnThreshold(
        int remainingDays,
        int thresholdDays,
        OccupancyStatus expected)
    {
        var status = LeaseOccupancyPolicy.DetermineStatus(
            hasActiveLease: true,
            remainingDays: remainingDays,
            expiringSoonThresholdDays: thresholdDays);

        Assert.Equal(expected, status);
    }

    private static readonly DateTime Today = new(2026, 6, 15);

    [Theory]
    [InlineData(30, 30, true)]
    [InlineData(31, 30, false)]
    [InlineData(31, 45, true)]
    [InlineData(46, 45, false)]
    public void IsExpiringSoon_ActiveLease_UsesGivenThreshold(int remainingDays, int threshold, bool expected)
    {
        var result = LeaseOccupancyPolicy.IsExpiringSoon(
            LeaseStatus.Active, Today.AddDays(-100), Today.AddDays(remainingDays), null, Today, threshold);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void IsExpiringSoon_TerminatedLease_UsesTerminationDateNotEndDate()
    {
        var result = LeaseOccupancyPolicy.IsExpiringSoon(
            LeaseStatus.Terminated, Today.AddDays(-100), Today.AddDays(300), Today.AddDays(5), Today, 30);

        Assert.True(result);
    }

    [Theory]
    [InlineData(LeaseStatus.Draft)]
    [InlineData(LeaseStatus.RevisionRequested)]
    [InlineData(LeaseStatus.Ended)]
    public void IsExpiringSoon_NonHoldingStatus_ReturnsFalse(LeaseStatus status)
    {
        var result = LeaseOccupancyPolicy.IsExpiringSoon(
            status, Today.AddDays(-100), Today.AddDays(5), null, Today, 30);

        Assert.False(result);
    }

    [Fact]
    public void IsExpiringSoon_TodayOutsideHoldRange_ReturnsFalse()
    {
        Assert.False(LeaseOccupancyPolicy.IsExpiringSoon(
            LeaseStatus.Active, Today.AddDays(-100), Today.AddDays(-1), null, Today, 30));
        Assert.False(LeaseOccupancyPolicy.IsExpiringSoon(
            LeaseStatus.Active, Today.AddDays(1), Today.AddDays(5), null, Today, 30));
    }
}
