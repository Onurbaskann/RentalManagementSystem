using KiraTakip.Domain.Tenants;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class TenantInputRulesTests
{
    [Theory]
    [InlineData("1234567890", true)]
    [InlineData("0000000000", true)]
    [InlineData("123456789", false)]
    [InlineData("12345678901", false)]
    [InlineData("12345678A0", false)]
    [InlineData("١٢٣٤٥٦٧٨٩٠", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTaxNoFormat_AcceptsOnlyTenAsciiDigits(string? taxNo, bool expected)
        => Assert.Equal(expected, TenantInputRules.IsTaxNoFormat(taxNo));

    [Theory]
    [InlineData("a@b.co", true)]
    [InlineData("gecersiz", false)]
    [InlineData("@b.co", false)]
    [InlineData("a@", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsEmailFormat_MatchesExpectation(string? email, bool expected)
        => Assert.Equal(expected, TenantInputRules.IsEmailFormat(email));

    [Fact]
    public void LengthRules_AcceptLimitAndRejectOneOver()
    {
        Assert.True(TenantInputRules.IsTenantNoWithinLimit(new string('a', TenantInputRules.TenantNoMaxLength)));
        Assert.False(TenantInputRules.IsTenantNoWithinLimit(new string('a', TenantInputRules.TenantNoMaxLength + 1)));
        Assert.True(TenantInputRules.IsNameWithinLimit(new string('a', TenantInputRules.NameMaxLength)));
        Assert.False(TenantInputRules.IsNameWithinLimit(new string('a', TenantInputRules.NameMaxLength + 1)));
        Assert.True(TenantInputRules.IsPhoneWithinLimit(new string('1', TenantInputRules.PhoneMaxLength)));
        Assert.False(TenantInputRules.IsPhoneWithinLimit(new string('1', TenantInputRules.PhoneMaxLength + 1)));
        Assert.True(TenantInputRules.IsEmailWithinLimit(new string('a', TenantInputRules.EmailMaxLength)));
        Assert.False(TenantInputRules.IsEmailWithinLimit(new string('a', TenantInputRules.EmailMaxLength + 1)));
    }
}

public class TenantValidatorParityTests
{
    private static TenantFormViewModel Valid() => new()
    {
        TenantNo = "KRC-000001",
        Name = "Test Kiracı",
        TaxNo = "1234567890",
        TaxOffice = "Test VD",
        Phone = "5551112233",
        Email = "test@example.com",
        Address = "Test adresi",
        TenantCategoryId = 1,
        SectorId = 2
    };

    private static bool Rejects(TenantFormViewModel model, string field)
        => new TenantFormViewModelValidator().Validate(model).Errors.Any(error => error.Field == field);

    [Fact]
    public void Valid_Passes() => Assert.True(new TenantFormViewModelValidator().Validate(Valid()).IsValid);

    [Fact]
    public void TenantNo_IsOptionalInForm()
    {
        var model = Valid();
        model.TenantNo = string.Empty;
        Assert.False(Rejects(model, nameof(model.TenantNo)));
    }

    [Fact]
    public void TenantNo_RejectsSameBoundaryAsRules()
    {
        var model = Valid();
        model.TenantNo = new string('a', TenantInputRules.TenantNoMaxLength);
        Assert.False(Rejects(model, nameof(model.TenantNo)));
        model.TenantNo = new string('a', TenantInputRules.TenantNoMaxLength + 1);
        Assert.True(Rejects(model, nameof(model.TenantNo)));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("123456789", true)]
    [InlineData("12345678901", true)]
    [InlineData("12345678AB", true)]
    [InlineData("1234567890", false)]
    public void TaxNo_RejectsSameAsRules(string taxNo, bool rejected)
    {
        var model = Valid();
        model.TaxNo = taxNo;
        Assert.Equal(rejected, Rejects(model, nameof(model.TaxNo)));
    }

    [Fact]
    public void RequiredFields_RejectBlank()
    {
        foreach (var field in new[] { "Name", "TaxOffice", "Phone", "Email", "Address" })
        {
            var model = Valid();
            typeof(TenantFormViewModel).GetProperty(field)!.SetValue(model, " ");
            Assert.True(Rejects(model, field), $"{field} boş reddedilmeli");
        }
    }

    [Fact]
    public void Lengths_RejectSameBoundariesAsRules()
    {
        var model = Valid();
        model.Name = new string('a', TenantInputRules.NameMaxLength + 1);
        Assert.True(Rejects(model, nameof(model.Name)));
        model.Name = new string('a', TenantInputRules.NameMaxLength);
        Assert.False(Rejects(model, nameof(model.Name)));

        model.Phone = new string('1', TenantInputRules.PhoneMaxLength + 1);
        Assert.True(Rejects(model, nameof(model.Phone)));
        model.Phone = new string('1', TenantInputRules.PhoneMaxLength);
        Assert.False(Rejects(model, nameof(model.Phone)));

        model.Email = "x@test.local".PadLeft(TenantInputRules.EmailMaxLength + 1, 'a');
        Assert.True(Rejects(model, nameof(model.Email)));
        model.Email = "x@test.local".PadLeft(TenantInputRules.EmailMaxLength, 'a');
        Assert.False(Rejects(model, nameof(model.Email)));
    }
}
