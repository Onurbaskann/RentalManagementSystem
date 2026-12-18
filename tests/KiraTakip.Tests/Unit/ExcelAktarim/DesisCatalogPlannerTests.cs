using KiraTakip.ExcelAktarim.Desis;
using KiraTakip.Models.Enums;
using static KiraTakip.Tests.Unit.ExcelAktarim.DesisTestData;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class DesisCatalogPlannerTests
{
    [Fact]
    public void Build_AddsOwnershipAndDistrictTypes_AndMergesDistrictCafeIntoCafe()
    {
        var plan = DesisCatalogPlanner.Build(
            [Place(1, "HAZ.001 A", type: "Kafe ve Kantin"), Place(2, "HAZ.002 B", type: "İlçeler Kafe ve Kantin"), Place(3, "HAZ.003 C", type: "ATM")],
            []);

        Assert.Contains(plan.SpaceTypes, t => t.Name == DesisConstants.OwnershipTypeName && t.DefaultUsage == SpaceUsage.NotRentable);
        Assert.Contains(plan.SpaceTypes, t => t.Name == DesisConstants.DistrictTypeName);
        Assert.Single(plan.SpaceTypes, t => t.Name == DesisConstants.CafeTypeName);
        Assert.DoesNotContain(plan.SpaceTypes, t => t.Name == DesisConstants.DistrictCafeTypeName);
        Assert.Contains(plan.SpaceTypes, t => t.Name == "ATM" && t.Code == "ATM");
    }

    [Fact]
    public void Build_TypeNamesDifferingOnlyByCase_AreOneType()
    {
        var plan = DesisCatalogPlanner.Build(
            [Place(1, "HAZ.001 A", type: "Kafe ve Kantin"), Place(2, "HAZ.002 B", type: "KAFE VE KANTİN")],
            []);

        Assert.Single(plan.SpaceTypes, t => t.Code == "KAFE_VE_KANTIN");
    }

    [Fact]
    public void Build_DefinesAttributesWithExpectedDataTypes()
    {
        var plan = DesisCatalogPlanner.Build([], []);

        Assert.Equal(AttributeDataType.Text, plan.Attributes.Single(a => a.Code == DesisAttributeNames.PaftaCode).DataType);
        Assert.Equal(AttributeDataType.Text, plan.Attributes.Single(a => a.Code == DesisAttributeNames.AdaCode).DataType);
        Assert.Equal(AttributeDataType.Text, plan.Attributes.Single(a => a.Code == DesisAttributeNames.ParselCode).DataType);
        Assert.Equal(AttributeDataType.Number, plan.Attributes.Single(a => a.Code == DesisAttributeNames.OpenAreaCode).DataType);
        Assert.Equal(AttributeDataType.Number, plan.Attributes.Single(a => a.Code == DesisAttributeNames.ClosedAreaCode).DataType);
        Assert.Equal(AttributeDataType.Boolean, plan.Attributes.Single(a => a.Code == DesisAttributeNames.UnknownAreaCode).DataType);
        Assert.Contains(plan.Attributes, a => a.Code == DesisAttributeNames.LocationCode);
    }

    [Fact]
    public void Build_SingleCategorySectorAndDocumentType()
    {
        var plan = DesisCatalogPlanner.Build([], []);

        Assert.Equal(DesisConstants.MissingMarker, plan.SectorName);
        Assert.Equal(DesisConstants.DocumentTypeName, plan.DocumentType.Name);
        Assert.Equal(DesisConstants.DocumentMaxBytes, plan.DocumentType.MaxBytes);
        Assert.False(plan.DocumentType.Required);
        Assert.Equal(20m, plan.RequiredVatRatePercent);
    }

    [Fact]
    public void Build_CpiRates_SkipsUnreadableAndDuplicateMonths()
    {
        var plan = DesisCatalogPlanner.Build(
            [],
            [Cpi(2021, 2, 1.5m), Cpi(2021, 2, 9m), new DesisCpiRateRow(9, 2021, null, 3m, true), Cpi(2021, 3, 2m, active: false)]);

        Assert.Equal(2, plan.CpiRates.Count);
        Assert.Equal(1.5m, plan.CpiRates.Single(r => r.Month == 2).Percent);
        Assert.False(plan.CpiRates.Single(r => r.Month == 3).IsActive);
        Assert.Equal(2, plan.Report.Count(r => r.Category == DesisReportCategory.Excluded));
    }
}
