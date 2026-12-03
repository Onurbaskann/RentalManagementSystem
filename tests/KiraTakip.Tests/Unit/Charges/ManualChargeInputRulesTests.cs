using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Common;

namespace KiraTakip.Tests;

public class ManualChargeInputRulesTests
{
    [Fact]
    public void LongestNote_LeavesRoomForCancellationReason()
    {
        var longestNote = new string('n', ManualChargeInputRules.NoteMaxLength);

        Assert.Equal(90, ManualChargeInputRules.CancellationReasonMaxLength(longestNote));
    }

    [Fact]
    public void AmountStep_MatchesAmountDecimals()
    {
        Assert.Equal(1m / (decimal)Math.Pow(10, ManualChargeInputRules.AmountDecimals), ManualChargeInputRules.AmountStep);
    }

    [Fact]
    public void Constants_MatchApprovedContract()
    {
        Assert.Equal(0.01m, ManualChargeInputRules.AmountMin);
        Assert.Equal(999_999_999.99m, ManualChargeInputRules.AmountMax);
        Assert.Equal(2, ManualChargeInputRules.AmountDecimals);
        Assert.Equal(200, ManualChargeInputRules.DescriptionMaxLength);
        Assert.Equal(400, ManualChargeInputRules.NoteMaxLength);
        Assert.Equal(500, ManualChargeInputRules.CancellationNoteMaxLength);
        Assert.Equal(" | İptal: ", ManualChargeInputRules.CancellationSeparator);
    }

    [Theory]
    [InlineData("0.01", true)]
    [InlineData("0.009", false)]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    public void IsAmountAtLeastMin_Boundaries(string amount, bool expected)
        => Assert.Equal(expected, ManualChargeInputRules.IsAmountAtLeastMin(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("10", true)]
    [InlineData("10.25", true)]
    [InlineData("1.001", false)]
    public void HasValidAmountDecimals_Boundaries(string amount, bool expected)
        => Assert.Equal(expected, ManualChargeInputRules.HasValidAmountDecimals(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void IsAmountAtMostMax_Boundaries()
    {
        Assert.True(ManualChargeInputRules.IsAmountAtMostMax(ManualChargeInputRules.AmountMax));
        Assert.False(ManualChargeInputRules.IsAmountAtMostMax(ManualChargeInputRules.AmountMax + 0.01m));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("100", true)]
    [InlineData("100.01", false)]
    [InlineData("-0.01", false)]
    public void IsValidVatRate_UsesVatPolicyRange(string rate, bool expected)
        => Assert.Equal(expected, ManualChargeInputRules.IsValidVatRate(decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void DueDate_RejectsDefaultAndOverflow()
    {
        Assert.False(ManualChargeInputRules.IsDueDateProvided(default));
        Assert.True(ManualChargeInputRules.IsDueDateProvided(new DateTime(2026, 9, 1)));
        Assert.True(ManualChargeInputRules.IsDueDateWithinRange(DateTime.MaxValue.AddDays(-1)));
        Assert.False(ManualChargeInputRules.IsDueDateWithinRange(DateTime.MaxValue.AddDays(-1).AddTicks(1)));
        Assert.False(ManualChargeInputRules.IsDueDateWithinRange(DateTime.MaxValue));
    }

    [Fact]
    public void Description_RequiredAndMaxLength()
    {
        Assert.False(ManualChargeInputRules.IsValidDescription(null));
        Assert.False(ManualChargeInputRules.IsValidDescription("   "));
        Assert.True(ManualChargeInputRules.IsValidDescription(new string('a', 200)));
        Assert.False(ManualChargeInputRules.IsValidDescription(new string('a', 201)));
    }

    [Fact]
    public void Note_OptionalAndMaxLength()
    {
        Assert.True(ManualChargeInputRules.IsValidNote(null));
        Assert.True(ManualChargeInputRules.IsValidNote(new string('a', 400)));
        Assert.False(ManualChargeInputRules.IsValidNote(new string('a', 401)));
    }

    [Theory]
    [InlineData(null, "neden", "neden")]
    [InlineData("", "neden", "neden")]
    [InlineData("not", "neden", "not | İptal: neden")]
    public void CombineCancellationNote_Formula(string? note, string reason, string expected)
        => Assert.Equal(expected, ManualChargeInputRules.CombineCancellationNote(note, reason));

    [Fact]
    public void CancellationReasonMaxLength_SubtractsNoteAndSeparator()
    {
        Assert.Equal(500, ManualChargeInputRules.CancellationReasonMaxLength(null));
        var note = new string('n', 100);
        var expected = 500 - 100 - ManualChargeInputRules.CancellationSeparator.Length;
        Assert.Equal(expected, ManualChargeInputRules.CancellationReasonMaxLength(note));
        Assert.Equal(0, ManualChargeInputRules.CancellationReasonMaxLength(new string('n', 500)));
    }

    [Fact]
    public void IsCancellationReasonWithinLimit_CombinedLengthBoundary()
    {
        var note = new string('n', 100);
        var max = ManualChargeInputRules.CancellationReasonMaxLength(note);
        Assert.True(ManualChargeInputRules.IsCancellationReasonWithinLimit(note, new string('r', max)));
        Assert.False(ManualChargeInputRules.IsCancellationReasonWithinLimit(note, new string('r', max + 1)));
        Assert.True(ManualChargeInputRules.IsCancellationReasonWithinLimit(null, new string('r', 500)));
        Assert.False(ManualChargeInputRules.IsCancellationReasonWithinLimit(null, new string('r', 501)));
    }
}

public class FieldRulesTests
{
    private enum Sample { A = 1, B = 2 }

    [Fact]
    public void IsRequired_RejectsNullEmptyAndWhitespace()
    {
        Assert.False(FieldRules.IsRequired(null));
        Assert.False(FieldRules.IsRequired(""));
        Assert.False(FieldRules.IsRequired(" \t"));
        Assert.True(FieldRules.IsRequired("x"));
    }

    [Fact]
    public void IsWithinMaxLength_AllowsNullAndBoundary()
    {
        Assert.True(FieldRules.IsWithinMaxLength(null, 3));
        Assert.True(FieldRules.IsWithinMaxLength("abc", 3));
        Assert.False(FieldRules.IsWithinMaxLength("abcd", 3));
    }

    [Fact]
    public void HasAtMostDecimals_ChecksScale()
    {
        Assert.True(FieldRules.HasAtMostDecimals(1.50m, 2));
        Assert.True(FieldRules.HasAtMostDecimals(1.5000m, 2));
        Assert.False(FieldRules.HasAtMostDecimals(1.505m, 2));
    }

    [Fact]
    public void IsInRange_IsInclusive()
    {
        Assert.True(FieldRules.IsInRange(0m, 0m, 100m));
        Assert.True(FieldRules.IsInRange(100m, 0m, 100m));
        Assert.False(FieldRules.IsInRange(100.01m, 0m, 100m));
        Assert.False(FieldRules.IsInRange(-0.01m, 0m, 100m));
    }

    [Fact]
    public void IsDefinedEnum_RejectsUndefinedValue()
    {
        Assert.True(FieldRules.IsDefinedEnum(Sample.A));
        Assert.False(FieldRules.IsDefinedEnum((Sample)99));
    }
}
