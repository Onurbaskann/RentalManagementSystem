using KiraTakip.ExcelAktarim;
using KiraTakip.ExcelAktarim.Desis;
using static KiraTakip.Tests.Unit.ExcelAktarim.DesisTestData;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class DesisTenantPlannerTests
{
    [Theory]
    [InlineData("1234567890", DesisTenantKind.Tuzel)]
    [InlineData("12345678901", DesisTenantKind.Gercek)]
    [InlineData("EKSIK-SATIR-001", DesisTenantKind.Tuzel)]
    public void Build_DetectsKindFromTaxNoLength(string taxNo, DesisTenantKind expected)
    {
        var plan = DesisTenantPlanner.Build([Tenant(1, taxNo)]);

        Assert.Equal(expected, Assert.Single(plan.Tenants).Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("123456789")]
    [InlineData("123456789012")]
    [InlineData("12345ABC90")]
    public void Build_InvalidTaxNo_IsRejectedAndContractUnmapped(string taxNo)
    {
        var plan = DesisTenantPlanner.Build([Tenant(1, taxNo)]);

        Assert.Empty(plan.Tenants);
        Assert.False(plan.TenantKeyByContract.ContainsKey(1));
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Rejected);
    }

    [Fact]
    public void Build_PlaceholderTaxNo_BecomesPlaceholderTenantResolvedAtApplyTime()
    {
        var plan = DesisTenantPlanner.Build([Tenant(41, "EKSIK-SATIR-007", title: "EKSIK-SATIR-007")]);

        var tenant = Assert.Single(plan.Tenants);
        Assert.True(tenant.IsPlaceholderTaxNo);
        Assert.Null(tenant.TaxNo);

        var input = DesisTenantPlanner.ResolveInput(tenant, "KRC-000012");
        Assert.Equal("0000000012", input.TaxNo);
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Placeholder && r.Message.Contains("Kimlik no"));
    }

    [Fact]
    public void Build_MissingEmail_UsesMissingEmailPatternAtResolve()
    {
        var plan = DesisTenantPlanner.Build([Tenant(1, "1234567890", email: "")]);

        var tenant = Assert.Single(plan.Tenants);
        Assert.Null(tenant.Email);
        Assert.Equal("eksik-KRC-000003@aktarim.invalid", DesisTenantPlanner.ResolveInput(tenant, "KRC-000003").Email);
    }

    [Fact]
    public void Build_ExistingEmail_IsKept()
    {
        var plan = DesisTenantPlanner.Build([Tenant(1, "1234567890", email: "kiraci@test.invalid")]);

        Assert.Equal("kiraci@test.invalid", DesisTenantPlanner.ResolveInput(plan.Tenants[0], "KRC-000001").Email);
    }

    [Fact]
    public void Build_MissingTaxOffice_LegalGetsMarker_PersonStaysEmpty()
    {
        var plan = DesisTenantPlanner.Build([Tenant(1, "1234567890", taxOffice: ""), Tenant(2, "12345678901", taxOffice: "")]);

        Assert.Equal(DesisConstants.MissingMarker, plan.Tenants.Single(t => t.Kind == DesisTenantKind.Tuzel).TaxOffice);
        Assert.Null(plan.Tenants.Single(t => t.Kind == DesisTenantKind.Gercek).TaxOffice);
    }

    [Fact]
    public void Build_PresentTaxOffice_IsKept()
    {
        var plan = DesisTenantPlanner.Build([Tenant(1, "12345678901", taxOffice: "Test VD")]);

        Assert.Equal("Test VD", plan.Tenants[0].TaxOffice);
    }

    [Fact]
    public void Build_MissingPhoneAndAddress_GetMarker()
    {
        var plan = DesisTenantPlanner.Build([Tenant(1, "1234567890", phone: "", address: "")]);

        Assert.Equal(DesisConstants.MissingMarker, plan.Tenants[0].Phone);
        Assert.Equal(DesisConstants.MissingMarker, plan.Tenants[0].Address);
    }

    [Fact]
    public void Build_LongNameAndPhone_AreTruncatedAndReported()
    {
        var plan = DesisTenantPlanner.Build([Tenant(1, "1234567890", title: new string('K', 250), phone: "0 555 " + new string('1', 40))]);

        var tenant = Assert.Single(plan.Tenants);
        Assert.Equal(ImportConstants.MaxTenantNameLength, tenant.Name.Length);
        Assert.Equal(ImportConstants.MaxPhoneLength, tenant.Phone.Length);
        Assert.DoesNotContain(' ', tenant.Phone);
        Assert.Equal(2, plan.Report.Count(r => r.Category == DesisReportCategory.Truncated));
    }

    [Fact]
    public void Build_SameTaxNoOnTwoContracts_MergesIntoOneTenantWithBothContracts()
    {
        var plan = DesisTenantPlanner.Build(
        [
            Tenant(1, "1234567890", title: "Test Kiraci A.S."),
            Tenant(2, "1234567890", title: "Test Kiraci AS")
        ]);

        var tenant = Assert.Single(plan.Tenants);
        Assert.Equal(new[] { 1, 2 }, tenant.ContractIds);
        Assert.Equal(tenant.Key, plan.TenantKeyByContract[1]);
        Assert.Equal(tenant.Key, plan.TenantKeyByContract[2]);
        Assert.Equal(new[] { "Test Kiraci AS" }, tenant.MergedVariants);
    }

    [Fact]
    public void Build_FirstNonEmptyValueWinsAcrossMergedRows()
    {
        var plan = DesisTenantPlanner.Build(
        [
            Tenant(1, "1234567890", email: "", phone: ""),
            Tenant(2, "1234567890", email: "kiraci@test.invalid", phone: "0555")
        ]);

        Assert.Equal("kiraci@test.invalid", plan.Tenants[0].Email);
        Assert.Equal("0555", plan.Tenants[0].Phone);
    }
}
