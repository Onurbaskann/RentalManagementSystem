using KiraTakip.Domain.Tenants;
using KiraTakip.Models.Enums;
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
    [InlineData("10000000146", true)]
    [InlineData("12345678950", true)]
    [InlineData("20000000282", true)]
    [InlineData("19090909018", true)]
    [InlineData("10000000147", false)]
    [InlineData("10000000156", false)]
    [InlineData("01234567840", false)]
    [InlineData("11111111111", false)]
    [InlineData("1000000014", false)]
    [InlineData("100000001466", false)]
    [InlineData("1000000014A", false)]
    [InlineData("١٠٠٠٠٠٠٠١٤٦", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTckn_FollowsOfficialAlgorithm(string? value, bool expected)
        => Assert.Equal(expected, TenantInputRules.IsTckn(value));

    [Theory]
    [InlineData(TenantType.Tuzel, "1234567890", true)]
    [InlineData(TenantType.Tuzel, "10000000146", false)]
    [InlineData(TenantType.Gercek, "10000000146", true)]
    [InlineData(TenantType.Gercek, "1234567890", false)]
    public void IsIdentityNo_DependsOnType(TenantType type, string value, bool expected)
        => Assert.Equal(expected, TenantInputRules.IsIdentityNo(type, value));

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(99, false)]
    public void IsValidType_AcceptsOnlyDefinedValues(int value, bool expected)
        => Assert.Equal(expected, TenantInputRules.IsValidType((TenantType)value));

    [Fact]
    public void TypeRules_TaxOfficeAndCommercialFields()
    {
        Assert.True(TenantInputRules.IsTaxOfficeRequired(TenantType.Tuzel));
        Assert.False(TenantInputRules.IsTaxOfficeRequired(TenantType.Gercek));
        Assert.True(TenantInputRules.AllowsCommercialRegistration(TenantType.Tuzel));
        Assert.False(TenantInputRules.AllowsCommercialRegistration(TenantType.Gercek));
    }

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
    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void Validator_RejectsUndefinedType(int value)
    {
        var model = Valid();
        model.Type = (TenantType)value;
        Assert.True(Rejects(model, nameof(model.Type)));
    }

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

    [Theory]
    [InlineData("", true)]
    [InlineData("1234567890", true)]
    [InlineData("10000000147", true)]
    [InlineData("10000000146", false)]
    public void Gercek_TaxNo_RequiresValidTckn(string taxNo, bool rejected)
    {
        var model = Valid();
        model.Type = TenantType.Gercek;
        model.TaxNo = taxNo;
        Assert.Equal(rejected, Rejects(model, nameof(model.TaxNo)));
    }

    [Fact]
    public void Gercek_TaxOffice_IsOptional_Tuzel_Required()
    {
        var model = Valid();
        model.TaxOffice = null;
        Assert.True(Rejects(model, nameof(model.TaxOffice)));
        model.Type = TenantType.Gercek;
        model.TaxNo = "10000000146";
        Assert.False(Rejects(model, nameof(model.TaxOffice)));
        Assert.True(new TenantFormViewModelValidator().Validate(model).IsValid);
    }

    [Fact]
    public void Gercek_NameMessage_UsesAdSoyad()
    {
        var model = Valid();
        model.Type = TenantType.Gercek;
        model.Name = " ";
        var error = new TenantFormViewModelValidator().Validate(model).Errors.Single(e => e.Field == nameof(model.Name));
        Assert.Contains("Ad Soyad", error.Message);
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

    [Theory]
    [InlineData(TenantType.Tuzel, "Tüzel", "Vergi No", "Firma Profili", "Kurum Bilgisi")]
    [InlineData(TenantType.Gercek, "Gerçek", "T.C. Kimlik No", "Kişisel Bilgiler", "Kişi Bilgisi")]
    public void DisplayLabels_FollowTenantType(TenantType type, string badge, string identity, string profile, string infoCard)
    {
        Assert.Equal(badge, TenantInputRules.TypeLabel(type));
        Assert.Equal(identity, TenantInputRules.IdentityNoLabel(type));
        Assert.Equal(profile, TenantInputRules.ProfileTitle(type));
        Assert.Equal(infoCard, TenantInputRules.InfoCardTitle(type));
    }
}
