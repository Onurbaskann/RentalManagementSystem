using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Documents;
using KiraTakip.Domain.Payments;
using KiraTakip.Domain.Tenants;
using KiraTakip.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

public class ParameterInputRulesArchitectureTests
{
    private static ApplicationDbContext ModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelOnly;Trusted_Connection=True")
            .Options;
        return new ApplicationDbContext(
            options,
            new DummyHttpContextAccessor(),
            new DummyCurrentUserContext(),
            TestBusinessClock.Create());
    }

    private static int? MaxLength<TEntity>(ApplicationDbContext context, string property)
        => context.Model.FindEntityType(typeof(TEntity))!.FindProperty(property)!.GetMaxLength();

    [Fact]
    public void CategoryColumns_FormLimitsFitWithinDb_AndCodeUsesSharedLimit()
    {
        using var context = ModelOnlyContext();
        var name = MaxLength<Category>(context, nameof(Category.Name));
        var code = MaxLength<Category>(context, nameof(Category.Code));

        Assert.Equal(CategoryColumnLimits.NameMaxLength, name);
        Assert.Equal(CategoryColumnLimits.CodeMaxLength, code);
        Assert.True(TenantCategoryInputRules.NameMaxLength <= name);
        Assert.True(SectorInputRules.NameMaxLength <= name);
        Assert.True(TenantCategoryInputRules.CodeMaxLength <= code);
        Assert.True(SectorInputRules.CodeMaxLength <= code);
    }

    [Fact]
    public void ChargeTypeColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(ChargeTypeInputRules.NameMaxLength, MaxLength<ChargeType>(context, nameof(ChargeType.Name)));
        Assert.Equal(ChargeTypeInputRules.CodeMaxLength, MaxLength<ChargeType>(context, nameof(ChargeType.Code)));
    }

    [Fact]
    public void DocumentTypeColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(DocumentTypeInputRules.NameMaxLength, MaxLength<DocumentType>(context, nameof(DocumentType.Name)));
        Assert.Equal(DocumentTypeInputRules.DescriptionMaxLength, MaxLength<DocumentType>(context, nameof(DocumentType.Description)));
        Assert.Equal(DocumentTypeInputRules.AllowedExtensionsMaxLength, MaxLength<DocumentType>(context, nameof(DocumentType.AllowedExtensions)));
        Assert.Equal(DocumentTypeInputRules.CodeMaxLength, MaxLength<DocumentType>(context, nameof(DocumentType.Code)));
    }

    [Fact]
    public void StoreColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(StoreInputRules.NameMaxLength, MaxLength<Store>(context, nameof(Store.Name)));
        Assert.Equal(StoreInputRules.DescriptionMaxLength, MaxLength<Store>(context, nameof(Store.Description)));
        Assert.Equal(StoreInputRules.CodeMaxLength, MaxLength<Store>(context, nameof(Store.Code)));
        Assert.Equal(StoreInputRules.MerchantIdMaxLength, MaxLength<StoreAccount>(context, nameof(StoreAccount.MerchantId)));
        Assert.Equal(StoreInputRules.MerchantUserMaxLength, MaxLength<StoreAccount>(context, nameof(StoreAccount.MerchantUser)));
    }

    [Fact]
    public void ProtectedMerchantPassword_HasNoColumnLimit_SoPasswordLimitAppliesToPlainText()
    {
        using var context = ModelOnlyContext();
        Assert.Null(MaxLength<StoreAccount>(context, nameof(StoreAccount.ProtectedMerchantPassword)));
    }
}
