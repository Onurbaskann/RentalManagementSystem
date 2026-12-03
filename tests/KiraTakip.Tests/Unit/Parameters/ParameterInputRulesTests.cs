using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Documents;
using KiraTakip.Domain.Payments;
using KiraTakip.Domain.Tenants;

namespace KiraTakip.Tests;

public class ParameterInputRulesTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("a", true)]
    public void NameProvided_RejectsBlank(string? value, bool expected)
    {
        Assert.Equal(expected, TenantCategoryInputRules.IsNameProvided(value));
        Assert.Equal(expected, SectorInputRules.IsNameProvided(value));
        Assert.Equal(expected, ChargeTypeInputRules.IsNameProvided(value));
        Assert.Equal(expected, DocumentTypeInputRules.IsNameProvided(value));
        Assert.Equal(expected, StoreInputRules.IsNameProvided(value));
    }

    [Fact]
    public void NameLimits_AreInclusive()
    {
        Assert.True(TenantCategoryInputRules.IsNameWithinLimit(new string('a', TenantCategoryInputRules.NameMaxLength)));
        Assert.False(TenantCategoryInputRules.IsNameWithinLimit(new string('a', TenantCategoryInputRules.NameMaxLength + 1)));
        Assert.True(ChargeTypeInputRules.IsNameWithinLimit(new string('a', ChargeTypeInputRules.NameMaxLength)));
        Assert.False(ChargeTypeInputRules.IsNameWithinLimit(new string('a', ChargeTypeInputRules.NameMaxLength + 1)));
        Assert.True(DocumentTypeInputRules.IsNameWithinLimit(new string('a', DocumentTypeInputRules.NameMaxLength)));
        Assert.False(DocumentTypeInputRules.IsNameWithinLimit(new string('a', DocumentTypeInputRules.NameMaxLength + 1)));
    }

    [Fact]
    public void StoreLimits_MeasureTrimmedValue()
    {
        Assert.True(StoreInputRules.IsNameWithinLimit(" " + new string('a', StoreInputRules.NameMaxLength) + " "));
        Assert.False(StoreInputRules.IsNameWithinLimit(new string('a', StoreInputRules.NameMaxLength + 1)));
        Assert.True(StoreInputRules.IsMerchantPasswordWithinLimit(new string('a', StoreInputRules.MerchantPasswordMaxLength)));
        Assert.False(StoreInputRules.IsMerchantPasswordWithinLimit(new string('a', StoreInputRules.MerchantPasswordMaxLength + 1)));
    }

    [Fact]
    public void NumericRanges_AreInclusive()
    {
        Assert.False(ChargeTypeInputRules.IsValidSortOrder(0));
        Assert.True(ChargeTypeInputRules.IsValidSortOrder(1));
        Assert.False(TenantCategoryInputRules.IsValidOrder(0));
        Assert.True(TenantCategoryInputRules.IsValidOrder(1));
        Assert.False(SectorInputRules.IsValidOrder(0));
        Assert.True(SectorInputRules.IsValidOrder(1));
        Assert.False(DocumentTypeInputRules.IsMaxSizeMbInRange(0));
        Assert.True(DocumentTypeInputRules.IsMaxSizeMbInRange(1));
        Assert.True(DocumentTypeInputRules.IsMaxSizeMbInRange(100));
        Assert.False(DocumentTypeInputRules.IsMaxSizeMbInRange(101));
        Assert.False(DocumentTypeInputRules.IsSortOrderInRange(0));
        Assert.True(DocumentTypeInputRules.IsSortOrderInRange(9999));
        Assert.False(DocumentTypeInputRules.IsSortOrderInRange(10000));
    }
}
