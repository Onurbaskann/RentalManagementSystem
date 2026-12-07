using KiraTakip.ExcelAktarim;
using KiraTakip.Helpers;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static KiraTakip.Tests.Unit.ExcelAktarim.ExcelAktarimTestData;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class ServiceInputMapperTests
{
    [Fact]
    public void RootSpace_MapsPlanFieldsAndAddress()
    {
        var plan = Plan(Row(2, AliKuscu, "Zemin", "101", "10", address: "Test Adres 1"));
        var root = plan.Spaces.Roots.Single();

        var input = ServiceInputMapper.ToSpaceInput(root, null, 7);

        Assert.Null(input.ParentId);
        Assert.Equal(7, input.SpaceTypeId);
        Assert.Equal(root.Code, input.Code);
        Assert.Equal(root.Name, input.Name);
        Assert.Equal(root.SortOrder, input.SortOrder);
        Assert.Equal(root.Description, input.Description);
        Assert.Equal(root.Area, input.Area);
        Assert.Equal(SpaceUsage.NotRentable, input.Usage);
        Assert.False(input.IsPreAllocatable);
        Assert.Equal(root.IsShared, input.IsShared);
        Assert.NotNull(input.Address);
        Assert.Equal(root.Address!.City, input.Address!.City);
        Assert.Equal(root.Address.Street, input.Address.Address);
    }

    [Fact]
    public void ChildSpace_WithPlannedAddress_SendsItToService()
    {
        var plan = Plan(
            Row(5, PiriReis, "Zemin", "K1", "10", address: "Konteyner 1"),
            Row(6, PiriReis, "Zemin", "K2", "10", address: "Konteyner 2"));
        var unit = Find(plan, "PIRIREIS/ZEMIN/K/K2");

        var input = ServiceInputMapper.ToSpaceInput(unit, 42, 9);

        Assert.NotNull(unit.Parent);
        Assert.NotNull(input.Address);
        Assert.Equal("Konteyner 2", input.Address!.Address);
    }

    [Fact]
    public void UnitSpace_IsRentableWithParentAndSharedFlag()
    {
        var plan = Plan(
            Row(2, AliKuscu, "2. Kat", "38", "30", total: "60", firm: "Firma A"),
            Row(3, AliKuscu, "2. Kat", "38", "30", total: "60", firm: "Firma B"));
        var unit = Find(plan, "B/2/38");

        var input = ServiceInputMapper.ToSpaceInput(unit, 42, 9);

        Assert.Equal(42, input.ParentId);
        Assert.Equal(SpaceUsage.Rentable, input.Usage);
        Assert.Equal(unit.IsShared, input.IsShared);
        Assert.True(input.IsShared);
        Assert.False(input.IsPreAllocatable);
        Assert.Equal(unit.Area, input.Area);
        Assert.Null(input.Address);
    }

    [Fact]
    public void Tenant_UsesGeneratedNumberForEmailAndMarksMissingRequiredFields()
    {
        var plan = Plan(Row(2, AliKuscu, "Zemin", "101", "10", firm: "Firma A", phone: "0 532 111 22 33", tenantType: "TİCARİ"));
        var tenant = plan.Tenants.Tenants.Single();

        var input = ServiceInputMapper.ToTenantInput(tenant, "K0001", 3, 5);

        Assert.Equal("K0001", input.TenantNo);
        Assert.Equal(tenant.Name, input.Name);
        Assert.Equal(tenant.Phone, input.Phone);
        Assert.Equal(TenantPlanner.EmailFor("K0001"), input.Email);
        Assert.Equal(3, input.TenantCategoryId);
        Assert.Equal(5, input.SectorId);
        Assert.Equal("0000000001", input.TaxNo);
        Assert.True(KiraTakip.Domain.Tenants.TenantInputRules.IsTaxNoFormat(input.TaxNo));
        Assert.Equal(ImportConstants.MissingMarker, input.TaxOffice);
        Assert.Equal(ImportConstants.MissingMarker, input.Address);
        Assert.Empty(input.Documents);
    }

    [Theory]
    [InlineData("K0001", "0000000001")]
    [InlineData("KRC-000273", "0000000273")]
    [InlineData("123456", "0000123456")]
    public void MissingTaxNo_IsTenDigitsAndUniquePerTenantNo(string tenantNo, string expected)
        => Assert.Equal(expected, TenantPlanner.MissingTaxNoFor(tenantNo));

    [Theory]
    [InlineData("K")]
    [InlineData("KRC-1234567")]
    public void MissingTaxNo_RejectsUnconvertibleTenantNo(string tenantNo)
        => Assert.Throws<InvalidOperationException>(() => TenantPlanner.MissingTaxNoFor(tenantNo));

    [Fact]
    public void SpaceType_MapsDefinition()
    {
        var def = ImportRules.TypeOf(SpaceKind.Office);

        var input = ServiceInputMapper.ToSpaceTypeInput(def, 4);

        Assert.Equal(def.Code, input.Code);
        Assert.Equal(def.Name, input.Name);
        Assert.Equal(4, input.SortOrder);
        Assert.Equal(SpaceUsage.Rentable, input.DefaultUsage);
        Assert.Equal(def.PreAllocatable, input.DefaultIsPreAllocatable);
    }

    [Fact]
    public void CategoryAndSectorCodes_DerivedByServiceMatchToolCodes()
    {
        foreach (var def in ImportRules.Categories.Append(ImportRules.MissingCategory))
            Assert.Equal(def.Code, CodeSlugger.ToCode(ServiceInputMapper.ToCategoryInput(def, 1).Name));

        Assert.Equal(ImportConstants.MissingCategoryCode, CodeSlugger.ToCode(ServiceInputMapper.ToMissingSectorInput(1).Name));
    }

    [Fact]
    public void ServiceProvider_ResolvesImportServicesWithoutConnectingToDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=.;Database=DBTeknoPark_Test;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();

        using var provider = ImportServices.Build(configuration);
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ISpaceService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ISpaceTypeService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ITenantService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ITenantCategoryService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ISectorService>());
    }
}
