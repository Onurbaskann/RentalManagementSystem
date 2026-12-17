using KiraTakip.ExcelAktarim;
using static KiraTakip.Tests.Unit.ExcelAktarim.ExcelAktarimTestData;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class SpacePlannerTests
{
    private static BuildingDef Building(string excelName) => ImportRules.FindBuilding(excelName)!;

    [Theory]
    [InlineData("A3-01", "A3")]
    [InlineData("001-01", "001")]
    [InlineData("016-3", "016")]
    [InlineData("NEK1", "NEK")]
    [InlineData("NEK5", "NEK")]
    [InlineData("ECO5", "ECO")]
    [InlineData("ICO12", "ICO")]
    public void ExtractPrefix_ReturnsExpectedPrefix(string code, string expected)
        => Assert.Equal(expected, SpacePlanner.ExtractPrefix(Building(AliKuscu), code));

    [Theory]
    [InlineData("38")]
    [InlineData("101")]
    [InlineData("KUCUK")]
    public void ExtractPrefix_ReturnsNull_ForNumericOrNonPatternCodes(string code)
        => Assert.Null(SpacePlanner.ExtractPrefix(Building(AliKuscu), code));

    [Fact]
    public void ExtractPrefix_IbniSinaSingleLetterA_IsNotPrefix()
    {
        Assert.Null(SpacePlanner.ExtractPrefix(Building(IbniSina), "A1"));
        Assert.Null(SpacePlanner.ExtractPrefix(Building(IbniSina), "A2"));
        Assert.Equal("A3", SpacePlanner.ExtractPrefix(Building(IbniSina), "A3-01"));
        Assert.Equal("A", SpacePlanner.ExtractPrefix(Building(AliKuscu), "A1"));
    }

    [Fact]
    public void CodeWithSpaces_HasSpacesRemoved()
    {
        var plan = Plan(Row(2, AliKuscu, "Zemin", "NEK 5", "10"));
        var unit = Find(plan, "B/ZEMIN/NEK5");
        Assert.Equal("NEK5", unit.Name);
    }

    [Fact]
    public void TwoRowsWithSamePrefix_AreGroupedUnderPrefixSpace()
    {
        var plan = Plan(
            Row(2, AliKuscu, "1. Kat", "NEK1", "10"),
            Row(3, AliKuscu, "1. Kat", "NEK2", "15.5"));

        var group = Find(plan, "B/1/NEK");
        Assert.Equal(PlannedRole.Group, group.Role);
        Assert.Equal(2, group.Children.Count);
        Assert.Equal(25.5m, group.Area);
        Assert.Equal(ImportConstants.SumDescription, group.Description);
    }

    [Fact]
    public void SingleRowPrefix_DoesNotOpenGroup()
    {
        var plan = Plan(
            Row(2, IbniSina, "Bodrum", "A3-00", "10"),
            Row(3, IbniSina, "1. Kat", "A3-01", "10"),
            Row(4, IbniSina, "1. Kat", "A3-02", "10"));

        var basement = Find(plan, "A/BODRUM/A3-00");
        Assert.Equal(PlannedRole.Unit, basement.Role);
        Assert.Equal(PlannedRole.Group, Find(plan, "A/1/A3").Role);
    }

    [Fact]
    public void IbniSinaA1AndA2_StayAsSeparateUnits()
    {
        var plan = Plan(
            Row(2, IbniSina, "Zemin", "A1", "10"),
            Row(3, IbniSina, "Zemin", "A2", "10"));

        Assert.Equal(PlannedRole.Unit, Find(plan, "A/ZEMIN/A1").Role);
        Assert.Equal(PlannedRole.Unit, Find(plan, "A/ZEMIN/A2").Role);
    }

    [Fact]
    public void RepeatedCode_CreatesNoSpace_AndIsListedAsAmbiguous()
    {
        var plan = Plan(
            Row(2, AliKuscu, "2. Kat", "39", "10"),
            Row(3, AliKuscu, "2. Kat", "39", "20"),
            Row(4, AliKuscu, "2. Kat", "40", "30"));

        Assert.DoesNotContain(plan.Spaces.All, s => s.Code.StartsWith("39", StringComparison.Ordinal));
        var ambiguous = Assert.Single(plan.Spaces.Ambiguous);
        Assert.Equal("39", ambiguous.Code);
        Assert.Equal(new[] { 2, 3 }, ambiguous.Rows.Select(r => r.RowNumber).ToArray());
        Assert.Equal(30m, Find(plan, "B/2").Area);
    }

    [Fact]
    public void RepeatedCode_FirmsStillBecomeTenants()
    {
        var plan = Plan(
            Row(2, AliKuscu, "2. Kat", "39", "10", firm: "Birinci Test Ltd.", tenantCategory: "Girişimci"),
            Row(3, AliKuscu, "2. Kat", "39", "20", firm: "İkinci Test Ltd.", tenantCategory: "Girişimci"),
            Row(4, AliKuscu, "2. Kat", "40", "30"));

        Assert.Contains(plan.Tenants.Tenants, t => t.Name == "Birinci Test Ltd.");
        Assert.Contains(plan.Tenants.Tenants, t => t.Name == "İkinci Test Ltd.");
    }

    [Fact]
    public void RepeatedCode_FloorWithOnlyAmbiguousRows_IsNotCreated()
    {
        var plan = Plan(
            Row(2, AliKuscu, "2. Kat", "39", "10"),
            Row(3, AliKuscu, "2. Kat", "39", "20"),
            Row(4, AliKuscu, "1. Kat", "11", "30"));

        Assert.DoesNotContain(plan.Spaces.All, s => s.FullCode == "B/2");
        Assert.Empty(plan.Errors);
    }

    [Fact]
    public void SameCodeOnDifferentFloors_IsNotAmbiguous()
    {
        var plan = Plan(
            Row(2, AliKuscu, "1. Kat", "39", "10"),
            Row(3, AliKuscu, "2. Kat", "39", "20"));

        Assert.Empty(plan.Spaces.Ambiguous);
        Assert.Equal(PlannedRole.Unit, Find(plan, "B/1/39").Role);
        Assert.Equal(PlannedRole.Unit, Find(plan, "B/2/39").Role);
    }

    [Fact]
    public void SharedUnitRule_RepeatedCode_BecomesSingleSharedSpaceWithTotalGross()
    {
        var plan = Plan(
            Row(2, AliKuscu, "2. Kat", "38", "30", total: "89.17"),
            Row(3, AliKuscu, "2. Kat", "38", "30", total: "89.17"),
            Row(4, AliKuscu, "2. Kat", "38", "29.17", total: "89.17"));

        var space = Find(plan, "B/2/38");
        Assert.Equal(PlannedRole.Unit, space.Role);
        Assert.Equal(ImportConstants.SharedDescription, space.Description);
        Assert.Equal(89.17m, space.Area);
        Assert.Empty(space.Children);
        Assert.Empty(plan.Spaces.Ambiguous);
    }

    [Fact]
    public void SharedUnitRule_InconsistentTotalGross_StaysAmbiguous()
    {
        var plan = Plan(
            Row(2, AliKuscu, "2. Kat", "38", "30", total: "89.17"),
            Row(3, AliKuscu, "2. Kat", "38", "30", total: "90"),
            Row(4, AliKuscu, "2. Kat", "40", "10"));

        Assert.Single(plan.Spaces.Ambiguous);
        Assert.DoesNotContain(plan.Spaces.All, s => s.Code == "38");
    }

    [Fact]
    public void Usage_OnlyUnitsAreRentable()
    {
        var plan = Plan(
            Row(2, AliKuscu, "1. Kat", "NEK1", "10"),
            Row(3, AliKuscu, "1. Kat", "NEK2", "10"),
            Row(4, AliKuscu, "1. Kat", "11", "10"));

        foreach (var node in plan.Spaces.All)
        {
            var expected = node.Role == PlannedRole.Unit
                ? KiraTakip.Models.Enums.SpaceUsage.Rentable
                : KiraTakip.Models.Enums.SpaceUsage.NotRentable;
            Assert.Equal(expected, SpacePlanner.UsageOf(node));
        }
    }

    [Fact]
    public void AliKuscuThirdFloor63_IsSkippedWithReason()
    {
        var plan = Plan(
            Row(2, AliKuscu, "3. Kat", "63", "10"),
            Row(3, AliKuscu, "3. Kat", "63", "12"),
            Row(4, AliKuscu, "3. Kat", "64", "14"));

        Assert.Equal(new[] { 2, 3 }, plan.Skipped.Select(s => s.RowNumber).ToArray());
        Assert.All(plan.Skipped, s => Assert.Contains("veri tutarsız", s.Reason));
        Assert.Single(plan.Spaces.All, s => s.Role == PlannedRole.Unit);
        Assert.Equal(PlannedRole.Unit, Find(plan, "B/3/64").Role);
    }

    [Fact]
    public void Same63InOtherBuildingOrFloor_IsNotSkipped()
    {
        var plan = Plan(
            Row(2, AliKuscu, "2. Kat", "63", "10"),
            Row(3, IbniSina, "3. Kat", "63", "10"));

        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void ParentAreas_AreSumsOfDirectChildren_BottomUp()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "NEK1", "10.005"),
            Row(3, AliKuscu, "Zemin", "NEK2", "20"),
            Row(4, AliKuscu, "Zemin", "101", "5"),
            Row(5, AliKuscu, "1. Kat", "102", "7.25"));

        Assert.Equal(10.01m, Find(plan, "B/ZEMIN/NEK/NEK1").Area);
        Assert.Equal(30.01m, Find(plan, "B/ZEMIN/NEK").Area);
        Assert.Equal(35.01m, Find(plan, "B/ZEMIN").Area);
        Assert.Equal(7.25m, Find(plan, "B/1").Area);
        Assert.Equal(42.26m, Find(plan, "B").Area);
        Assert.Equal(ImportConstants.SumDescription, Find(plan, "B").Description);
        Assert.Null(Find(plan, "B/ZEMIN/101").Description);
    }

    [Fact]
    public void OpenOfficeAndIncubationGroups_UnitsBecomeDesks_OthersKeepType()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "ECO1", "10", type: "Açık Ofis"),
            Row(3, AliKuscu, "Zemin", "ECO2", "10", type: "Açık Ofis"),
            Row(4, AliKuscu, "Zemin", "KUL1", "10", type: "Kuluçka"),
            Row(5, AliKuscu, "Zemin", "KUL2", "10", type: "Kuluçka"),
            Row(6, AliKuscu, "Zemin", "NEK1", "10", type: "Ofis"),
            Row(7, AliKuscu, "Zemin", "NEK2", "10", type: "Ofis"),
            Row(8, AliKuscu, "Zemin", "300", "10", type: "Açık Ofis"));

        Assert.Equal(SpaceKind.OpenOffice, Find(plan, "B/ZEMIN/ECO").Kind);
        Assert.All(Find(plan, "B/ZEMIN/ECO").Children, c => Assert.Equal(SpaceKind.Desk, c.Kind));
        Assert.Equal(SpaceKind.Incubation, Find(plan, "B/ZEMIN/KUL").Kind);
        Assert.All(Find(plan, "B/ZEMIN/KUL").Children, c => Assert.Equal(SpaceKind.Desk, c.Kind));
        Assert.All(Find(plan, "B/ZEMIN/NEK").Children, c => Assert.Equal(SpaceKind.Office, c.Kind));
        Assert.Equal(SpaceKind.OpenOffice, Find(plan, "B/ZEMIN/300").Kind);
    }

    [Fact]
    public void MixedOpenOfficeGroup_OnlyOpenOfficeRowsBecomeDesks()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "ECO-01", "7", type: "Açık Ofis"),
            Row(3, AliKuscu, "Zemin", "ECO-02", "7", type: "Açık Ofis"),
            Row(4, AliKuscu, "Zemin", "ECO-03", "11", type: "Ofis"));

        Assert.Equal(SpaceKind.OpenOffice, Find(plan, "B/ZEMIN/ECO").Kind);
        Assert.Equal(SpaceKind.Desk, Find(plan, "B/ZEMIN/ECO/ECO-01").Kind);
        Assert.Equal(SpaceKind.Desk, Find(plan, "B/ZEMIN/ECO/ECO-02").Kind);
        Assert.Equal(SpaceKind.Office, Find(plan, "B/ZEMIN/ECO/ECO-03").Kind);
    }

    [Fact]
    public void GroupType_IsMajorityOfUnitTypes()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "NEK1", "10", type: "Depo"),
            Row(3, AliKuscu, "Zemin", "NEK2", "10", type: "Ofis"),
            Row(4, AliKuscu, "Zemin", "NEK3", "10", type: "Ofis"));

        Assert.Equal(SpaceKind.Office, Find(plan, "B/ZEMIN/NEK").Kind);
        Assert.Equal(SpaceKind.Storage, Find(plan, "B/ZEMIN/NEK/NEK1").Kind);
    }

    [Fact]
    public void BuildingsAndFloors_AreOrderedAndUseConfiguredCodes()
    {
        var plan = Plan(
            Row(2, PiriReis, "2. Kat", "1", "10"),
            Row(3, IbniSina, "Zemin", "1", "10"),
            Row(4, IbniSina, "Bodrum", "2", "10"));

        Assert.Equal(new[] { "A", "PIRIREIS" }, plan.Spaces.Roots.Select(r => r.Code).ToArray());
        Assert.Equal(new[] { "BODRUM", "ZEMIN" }, plan.Spaces.Roots[0].Children.Select(c => c.Code).ToArray());
        Assert.Equal(IbniSina, plan.Spaces.Roots[0].Name);
        Assert.All(plan.Spaces.All.Where(s => s.Role != PlannedRole.Unit), s => Assert.True(s.Area > 0));
    }

    [Fact]
    public void Addresses_RootGetsMostFrequent_PiriReisUnitsGetOwn()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "1", "10", address: "Sokak 1"),
            Row(3, AliKuscu, "Zemin", "2", "10", address: "Sokak 2"),
            Row(4, AliKuscu, "Zemin", "3", "10", address: "Sokak 2"),
            Row(5, PiriReis, "Zemin", "K1", "10", address: "Konteyner 1"),
            Row(6, PiriReis, "Zemin", "K2", "10", address: "Konteyner 2"));

        var root = Find(plan, "B");
        Assert.Equal("Sokak 2", root.Address!.Street);
        Assert.Equal(ImportConstants.MissingMarker, root.Address.City);
        Assert.Null(Find(plan, "B/ZEMIN/1").Address);
        Assert.Equal("Konteyner 1", Find(plan, "PIRIREIS").Address!.Street);
        Assert.Equal("Konteyner 2", Find(plan, "PIRIREIS/ZEMIN/K/K2").Address!.Street);
    }

    [Fact]
    public void GroupCodeClashingWithUnitCode_ProducesError()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "NEK", "10"),
            Row(3, AliKuscu, "Zemin", "NEK-1", "10"),
            Row(4, AliKuscu, "Zemin", "NEK-2", "10"));

        Assert.NotEmpty(plan.Errors);
    }
}
