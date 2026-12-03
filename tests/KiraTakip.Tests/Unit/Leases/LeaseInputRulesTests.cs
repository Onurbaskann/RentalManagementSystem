using KiraTakip.Domain.Leases;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class LeaseInputRulesTests
{
    [Theory]
    [InlineData("0", true)]
    [InlineData("25.5", true)]
    [InlineData("999.99", true)]
    [InlineData("-0.01", false)]
    [InlineData("1000", false)]
    [InlineData("999.991", false)]
    public void InflationRate_AcceptsOnlyZeroToMax(string value, bool expected)
        => Assert.Equal(expected, LeaseInputRules.IsValidInflationRate(
            decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void InflationRate_PartsSplitTheRange()
    {
        Assert.False(LeaseInputRules.IsInflationRateNotNegative(-1m));
        Assert.True(LeaseInputRules.IsInflationRateNotNegative(0m));
        Assert.True(LeaseInputRules.IsInflationRateAtMostMax(LeaseInputRules.InflationRateMax));
        Assert.False(LeaseInputRules.IsInflationRateAtMostMax(LeaseInputRules.InflationRateMax + 0.01m));
    }

    [Fact]
    public void RentAmount_BoundsAreInclusive()
    {
        Assert.True(LeaseInputRules.IsRentAmountNotNegative(0m));
        Assert.False(LeaseInputRules.IsRentAmountNotNegative(-0.01m));
        Assert.True(LeaseInputRules.IsRentAmountAtMostMax(LeaseInputRules.RentAmountMax));
        Assert.False(LeaseInputRules.IsRentAmountAtMostMax(LeaseInputRules.RentAmountMax + 0.01m));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("100", true)]
    [InlineData("100.01", false)]
    [InlineData("-1", false)]
    public void VatRate_UsesVatPolicyRange(string value, bool expected)
        => Assert.Equal(expected, LeaseInputRules.IsValidVatRate(
            decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void ActivityDescription_AllowsNullAndExactLimit()
    {
        Assert.True(LeaseInputRules.IsValidActivityDescription(null));
        Assert.True(LeaseInputRules.IsValidActivityDescription(new string('a', LeaseInputRules.ActivityDescriptionMaxLength)));
        Assert.False(LeaseInputRules.IsValidActivityDescription(new string('a', LeaseInputRules.ActivityDescriptionMaxLength + 1)));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Kiracı talebi", true)]
    public void TerminationReason_IsRequired(string? reason, bool expected)
        => Assert.Equal(expected, LeaseInputRules.IsTerminationReasonProvided(reason));

    [Fact]
    public void TerminationReason_LimitIsInclusiveAndFitsActivityDescription()
    {
        Assert.True(LeaseInputRules.IsTerminationReasonWithinLimit(new string('a', LeaseInputRules.TerminationReasonMaxLength)));
        Assert.False(LeaseInputRules.IsTerminationReasonWithinLimit(new string('a', LeaseInputRules.TerminationReasonMaxLength + 1)));
        Assert.True(LeaseInputRules.TerminationReasonMaxLength <= LeaseInputRules.ActivityDescriptionMaxLength);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(-1, false)]
    public void DueDateRuleType_MustBeDefined(int value, bool expected)
        => Assert.Equal(expected, LeaseInputRules.IsValidDueDateRuleType((DueDateRuleType)value));

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(31, true)]
    [InlineData(32, false)]
    public void DueDay_UsesSchedulePolicyRange(int dueDay, bool expected)
        => Assert.Equal(expected, LeaseInputRules.IsValidDueDay(dueDay));

    [Fact]
    public void StartDate_DefaultIsMissing()
    {
        Assert.False(LeaseInputRules.IsStartDateProvided(default));
        Assert.True(LeaseInputRules.IsStartDateProvided(new DateTime(2026, 1, 1)));
    }

    [Fact]
    public void DuplicateChargeType_DetectedOnlyWhenRepeated()
    {
        Assert.False(LeaseInputRules.HasDuplicateChargeType([]));
        Assert.False(LeaseInputRules.HasDuplicateChargeType([1, 2, 3]));
        Assert.True(LeaseInputRules.HasDuplicateChargeType([1, 2, 1]));
    }
}
