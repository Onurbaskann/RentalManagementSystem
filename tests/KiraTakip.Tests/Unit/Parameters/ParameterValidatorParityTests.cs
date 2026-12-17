using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Documents;
using KiraTakip.Domain.Payments;
using KiraTakip.Domain.Tenants;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class ParameterValidatorParityTests
{
    private static bool Rejects<T>(KiraTakip.Infrastructure.Validation.IValidator<T> validator, T model, string field)
    {
        var result = validator.Validate(model);
        return !result.IsValid && result.Errors.Any(error => error.Field == field);
    }

    [Fact]
    public void Category_NameAndOrder_MatchRules()
    {
        var validator = new CategoryFormViewModelValidator();
        var model = new CategoryFormViewModel { Name = new string('a', TenantCategoryInputRules.NameMaxLength), Order = TenantCategoryInputRules.OrderMin };
        Assert.True(validator.Validate(model).IsValid);

        model.Name = new string('a', TenantCategoryInputRules.NameMaxLength + 1);
        Assert.True(Rejects(validator, model, nameof(model.Name)));
        model.Name = "  ";
        Assert.True(Rejects(validator, model, nameof(model.Name)));
        model.Name = "Ad";
        model.Order = TenantCategoryInputRules.OrderMin - 1;
        Assert.True(Rejects(validator, model, nameof(model.Order)));
    }

    [Fact]
    public void Category_And_Sector_SharedFormUsesIdenticalLimits()
    {
        Assert.Equal(TenantCategoryInputRules.NameMaxLength, SectorInputRules.NameMaxLength);
        Assert.Equal(TenantCategoryInputRules.OrderMin, SectorInputRules.OrderMin);
    }

    [Fact]
    public void ChargeType_Name_MatchesRules()
    {
        var validator = new ChargeTypeFormViewModelValidator();
        var model = new ChargeTypeFormViewModel { Name = new string('a', ChargeTypeInputRules.NameMaxLength) };
        Assert.True(validator.Validate(model).IsValid);
        model.Name = new string('a', ChargeTypeInputRules.NameMaxLength + 1);
        Assert.True(Rejects(validator, model, nameof(model.Name)));
        model.Name = "";
        Assert.True(Rejects(validator, model, nameof(model.Name)));
        model.Name = "Ad";
        model.SortOrder = ChargeTypeInputRules.SortOrderMin - 1;
        Assert.True(Rejects(validator, model, nameof(model.SortOrder)));
        model.SortOrder = ChargeTypeInputRules.SortOrderMin;
        Assert.True(validator.Validate(model).IsValid);
    }

    [Fact]
    public void DocumentType_AllFields_MatchRules()
    {
        var validator = new DocumentTypeFormViewModelValidator();
        DocumentTypeFormViewModel Valid() => new()
        {
            Name = new string('a', DocumentTypeInputRules.NameMaxLength),
            Description = new string('a', DocumentTypeInputRules.DescriptionMaxLength),
            AllowedExtensions = new string('a', DocumentTypeInputRules.AllowedExtensionsMaxLength),
            MaxSizeMb = DocumentTypeInputRules.MaxSizeMbMax,
            SortOrder = DocumentTypeInputRules.SortOrderMax
        };
        Assert.True(validator.Validate(Valid()).IsValid);

        var m = Valid(); m.Name += "a";
        Assert.True(Rejects(validator, m, nameof(m.Name)));
        m = Valid(); m.Description += "a";
        Assert.True(Rejects(validator, m, nameof(m.Description)));
        m = Valid(); m.AllowedExtensions += "a";
        Assert.True(Rejects(validator, m, nameof(m.AllowedExtensions)));
        m = Valid(); m.AllowedExtensions = " ";
        Assert.True(Rejects(validator, m, nameof(m.AllowedExtensions)));
        m = Valid(); m.MaxSizeMb = DocumentTypeInputRules.MaxSizeMbMax + 1;
        Assert.True(Rejects(validator, m, nameof(m.MaxSizeMb)));
        m = Valid(); m.MaxSizeMb = DocumentTypeInputRules.MaxSizeMbMin - 1;
        Assert.True(Rejects(validator, m, nameof(m.MaxSizeMb)));
        m = Valid(); m.SortOrder = DocumentTypeInputRules.SortOrderMax + 1;
        Assert.True(Rejects(validator, m, nameof(m.SortOrder)));
        m = Valid(); m.TargetEntity = KiraTakip.Models.Enums.DocumentOwnerType.Lease;
        m.ApplicableTenantType = KiraTakip.Models.Enums.DocumentTenantScope.Tuzel;
        Assert.True(Rejects(validator, m, nameof(m.ApplicableTenantType)));
        m = Valid(); m.ApplicableTenantType = KiraTakip.Models.Enums.DocumentTenantScope.Gercek;
        Assert.True(validator.Validate(m).IsValid);
        m = Valid(); m.SortOrder = DocumentTypeInputRules.SortOrderMin - 1;
        Assert.True(Rejects(validator, m, nameof(m.SortOrder)));
    }

    [Fact]
    public void Store_NameAndDescription_MatchRules()
    {
        var validator = new StoreFormViewModelValidator();
        var model = new StoreFormViewModel
        {
            Name = new string('a', StoreInputRules.NameMaxLength),
            Description = new string('a', StoreInputRules.DescriptionMaxLength)
        };
        Assert.True(validator.Validate(model).IsValid);
        model.Name += "a";
        Assert.True(Rejects(validator, model, nameof(model.Name)));
        model.Name = " ";
        Assert.True(Rejects(validator, model, nameof(model.Name)));
        model.Name = "Ad";
        model.Description += "a";
        Assert.True(Rejects(validator, model, nameof(model.Description)));
    }

    [Fact]
    public void StoreAccount_MerchantFields_MatchRules()
    {
        var validator = new StoreAccountFormViewModelValidator();
        StoreAccountFormViewModel Valid() => new()
        {
            MerchantId = new string('a', StoreInputRules.MerchantIdMaxLength),
            MerchantUser = new string('a', StoreInputRules.MerchantUserMaxLength),
            MerchantPassword = new string('a', StoreInputRules.MerchantPasswordMaxLength)
        };
        Assert.True(validator.Validate(Valid()).IsValid);

        var m = Valid(); m.MerchantId += "a";
        Assert.True(Rejects(validator, m, nameof(m.MerchantId)));
        m = Valid(); m.MerchantUser += "a";
        Assert.True(Rejects(validator, m, nameof(m.MerchantUser)));
        m = Valid(); m.MerchantPassword += "a";
        Assert.True(Rejects(validator, m, nameof(m.MerchantPassword)));
        m = Valid(); m.MerchantPassword = "  ";
        Assert.True(Rejects(validator, m, nameof(m.MerchantPassword)));
    }
}
