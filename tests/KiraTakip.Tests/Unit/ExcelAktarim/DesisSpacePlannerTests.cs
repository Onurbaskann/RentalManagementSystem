using KiraTakip.ExcelAktarim.Desis;
using KiraTakip.Models.Enums;
using static KiraTakip.Tests.Unit.ExcelAktarim.DesisTestData;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class DesisSpacePlannerTests
{
    private static DesisPlannedSpace Find(DesisSpacePlan plan, string key) => plan.Spaces.Single(s => s.Key == key);

    [Fact]
    public void Build_CreatesOwnershipRoots_WithFixedCodesTypeAndAddress()
    {
        var plan = DesisSpacePlanner.Build(
        [
            Place(1, "HAZ.001 TEST YER A", "HAZ", contract: 1),
            Place(2, "E.Ü.002 TEST YER B", "E.Ü.", contract: 2),
            Place(3, "E.Ü.003 TEST YER C", "E.Ü.-HAZ", contract: 3)
        ]);

        var roots = plan.Spaces.Where(s => s.Depth == 0).ToList();
        Assert.Equal(new[] { "EU", "HAZ", "EU-HAZ" }, roots.Select(r => r.Code).OrderBy(c => c == "EU" ? 0 : c == "HAZ" ? 1 : 2));
        Assert.All(roots, r =>
        {
            Assert.Equal(DesisConstants.OwnershipTypeName, r.TypeName);
            Assert.Equal(SpaceUsage.NotRentable, r.Usage);
            Assert.Equal(DesisConstants.DefaultCity, r.City);
            Assert.Null(r.ParentKey);
        });
        Assert.Equal("EU-HAZ/BORNOVA/E.Ü.003", plan.Spaces.Single(s => s.Code == "E.Ü.003").Key);
    }

    [Fact]
    public void Build_PlacesParentsBeforeChildren()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.001 A", contract: 1), Place(2, "E.Ü.002 B", "E.Ü.", contract: 2)]);

        var indexByKey = plan.Spaces.Select((s, i) => (s.Key, i)).ToDictionary(x => x.Key, x => x.i);
        Assert.All(plan.Spaces.Where(s => s.ParentKey is not null), s => Assert.True(indexByKey[s.ParentKey!] < indexByKey[s.Key]));
    }

    [Fact]
    public void Build_NameWithoutDistrict_GoesToBornovaWithAssumptionReport()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.001 TEST FAKULTE KAFE", contract: 1)]);

        var place = plan.Spaces.Single(s => s.Code == "HAZ.001");
        Assert.Equal("HAZ/BORNOVA", place.ParentKey);
        Assert.True(place.IsDistrictAssumed);
        Assert.Equal(DesisConstants.DefaultDistrictName, Find(plan, "HAZ/BORNOVA").Name);
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Assumption && r.Subject == "Yer HAZ.001");
    }

    [Fact]
    public void Build_NameWithBornova_NoAssumptionReport()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.001 TEST BORNOVA KAFE", contract: 1)]);

        var place = plan.Spaces.Single(s => s.Code == "HAZ.001");
        Assert.Equal("HAZ/BORNOVA", place.ParentKey);
        Assert.False(place.IsDistrictAssumed);
        Assert.DoesNotContain(plan.Report, r => r.Topic == DesisReportTopic.DistrictAssumed);
    }

    [Theory]
    [InlineData("HAZ.001 TEST ÇEŞME KAMPUSU", "CESME", "Çeşme")]
    [InlineData("HAZ.001 Test Karşıyaka'daki yer", "KARSIYAKA", "Karşıyaka")]
    [InlineData("HAZ.001 TEST ÖDEMİŞ", "ODEMIS", "Ödemiş")]
    [InlineData("HAZ.001 TEST BAYINDIR", "BAYINDIR", "Bayındır")]
    public void Build_NameWithDistrict_UsesThatDistrictNode(string placeName, string districtCode, string districtName)
    {
        var plan = DesisSpacePlanner.Build([Place(1, placeName, contract: 1)]);

        var district = Find(plan, $"HAZ/{districtCode}");
        Assert.Equal(districtName, district.Name);
        Assert.Equal(DesisConstants.DistrictTypeName, district.TypeName);
        Assert.Equal(SpaceUsage.NotRentable, district.Usage);
        Assert.False(plan.Spaces.Single(s => s.Code == "HAZ.001").IsDistrictAssumed);
    }

    [Fact]
    public void Build_ZeroArea_BecomesOneSquareMeterWithUnknownAreaAttribute()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.001 A", contract: 1, open: 0m, closed: 0m)]);

        var place = plan.Spaces.Single(s => s.Code == "HAZ.001");
        Assert.Equal(1m, place.Area);
        Assert.Equal(bool.TrueString, place.Attributes[DesisAttributeNames.UnknownAreaCode]);
        Assert.Equal(1m, Find(plan, "HAZ").Area);
    }

    [Fact]
    public void Build_AreaIsOpenPlusClosed_AndRollsUpToDistrictAndRoot()
    {
        var plan = DesisSpacePlanner.Build(
        [
            Place(1, "HAZ.001 A", contract: 1, open: 10.5m, closed: 4.25m),
            Place(2, "HAZ.002 B", contract: 2, open: 20m, closed: null)
        ]);

        var first = plan.Spaces.Single(s => s.Code == "HAZ.001");
        Assert.Equal(14.75m, first.Area);
        Assert.Equal("10.5", first.Attributes[DesisAttributeNames.OpenAreaCode]);
        Assert.Equal("4.25", first.Attributes[DesisAttributeNames.ClosedAreaCode]);
        Assert.Equal(34.75m, Find(plan, "HAZ/BORNOVA").Area);
        Assert.Equal(34.75m, Find(plan, "HAZ").Area);
    }

    [Fact]
    public void Build_PlaceholderTitleDeedValues_AreCarriedAsIs()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.001 A", contract: 1, pafta: "-")]);

        var place = plan.Spaces.Single(s => s.Code == "HAZ.001");
        Assert.Equal("-", place.Attributes[DesisAttributeNames.PaftaCode]);
        Assert.Equal("A1", place.Attributes[DesisAttributeNames.AdaCode]);
        Assert.Equal("S1", place.Attributes[DesisAttributeNames.ParselCode]);
    }

    [Fact]
    public void Build_DuplicateCode_KeepsContractedRecordAndReportsTheOther()
    {
        var plan = DesisSpacePlanner.Build(
        [
            Place(1, "E.Ü.075 TEST KANTIN", "E.Ü.", contract: null, rent: 1500m),
            Place(2, "E.Ü.075 TEST KANTIN", "E.Ü.", contract: 13, rent: 4500m)
        ]);

        var place = Assert.Single(plan.Spaces, s => s.Code == "E.Ü.075");
        Assert.Equal(13, place.SourceContractId);
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Excluded && r.Message.Contains("sözleşmesiz"));
        Assert.Equal(new[] { "EU/BORNOVA/E.Ü.075" }, plan.LeafKeysByContract[13]);
    }

    [Fact]
    public void Build_DuplicateCodeWithTwoContracts_RejectsSecond()
    {
        var plan = DesisSpacePlanner.Build(
        [
            Place(1, "HAZ.001 A", contract: 1),
            Place(2, "HAZ.001 A", contract: 2)
        ]);

        Assert.Single(plan.Spaces, s => s.Code == "HAZ.001");
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Rejected);
        Assert.False(plan.LeafKeysByContract.ContainsKey(2));
    }

    [Fact]
    public void Build_PlaceWithoutContract_IsKeptAsEmptyRentablePlace()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.186 TEST OKUL", type: "Okul", contract: null)]);

        var place = plan.Spaces.Single(s => s.Code == "HAZ.186");
        Assert.Equal(SpaceUsage.Rentable, place.Usage);
        Assert.Empty(plan.LeafKeysByContract);
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Info && r.Subject == "Yer HAZ.186");
    }

    [Fact]
    public void Build_UnknownOwnershipOrMissingCode_IsRejected()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.001 A", "XYZ", contract: 1), Place(2, "KODSUZ YER", contract: 2)]);

        Assert.Empty(plan.Spaces);
        Assert.Equal(2, plan.Report.Count(r => r.Category == DesisReportCategory.Rejected));
    }

    [Fact]
    public void Build_LongName_IsTruncatedAndReported()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.001 " + new string('A', 250), contract: 1)]);

        Assert.Equal(200, plan.Spaces.Single(s => s.Code == "HAZ.001").Name.Length);
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Truncated);
    }

    [Fact]
    public void Build_MultiPoint_SplitsAreaAcrossEightPoints_WithCentRemainderOnFirstPoints()
    {
        var plan = DesisSpacePlanner.Build(
            [Place(1, "HAZ.234 8 (SEKİZ) ADET TEST TABELASI YERİ", contract: 5, type: "Tabela", open: 189m, closed: null)]);

        var parent = plan.Spaces.Single(s => s.Code == "HAZ.234");
        var points = plan.Spaces.Where(s => s.ParentKey == parent.Key).ToList();
        Assert.Equal(SpaceUsage.NotRentable, parent.Usage);
        Assert.Equal(189m, parent.Area);
        Assert.Equal(8, points.Count);
        Assert.Equal(4, points.Count(p => p.Area == 23.63m));
        Assert.Equal(4, points.Count(p => p.Area == 23.62m));
        Assert.Equal(189m, points.Sum(p => p.Area));
        Assert.Equal(23.63m, points[0].Area);
        Assert.Equal(23.62m, points[7].Area);
        Assert.All(points, p =>
        {
            Assert.Equal(SpaceUsage.Rentable, p.Usage);
            Assert.Equal(DesisConstants.MissingMarker, p.Attributes[DesisAttributeNames.LocationCode]);
        });
        Assert.Equal("HAZ.234 Tabela 1", points[0].Name);
        Assert.Equal(points.Select(p => p.Key), plan.LeafKeysByContract[5]);
        Assert.Equal(189m, Find(plan, "HAZ").Area);
    }

    [Fact]
    public void Build_MultiPoint_ParenthesisNames_BecomePointNamesAndLocation()
    {
        var plan = DesisSpacePlanner.Build(
            [Place(1, "HAZ.250 TEST KANTİNLERİ 3 adet (Ab Cd - Ef - Gh Ij)", contract: 5, type: "Kantin", open: 70m)]);

        var points = plan.Spaces.Where(s => s.Depth == 3).ToList();
        Assert.Equal(new[] { "HAZ.250 Kantin \u2013 Ab Cd", "HAZ.250 Kantin \u2013 Ef", "HAZ.250 Kantin \u2013 Gh Ij" }, points.Select(p => p.Name));
        Assert.Equal(new[] { "Ab Cd", "Ef", "Gh Ij" }, points.Select(p => p.Attributes[DesisAttributeNames.LocationCode]));
    }

    [Fact]
    public void Build_MultiPoint_NumberedList_BecomesPointNames()
    {
        var plan = DesisSpacePlanner.Build(
            [Place(1, "HAZ.230 TEST YERLERI 1.Bir Yer 2.Iki 3.Uc Yer 4.Dort", contract: 5, type: "Kargomatik", open: 40m)]);

        var points = plan.Spaces.Where(s => s.Depth == 3).ToList();
        Assert.Equal(4, points.Count);
        Assert.Equal("Uc Yer", points[2].Attributes[DesisAttributeNames.LocationCode]);
        Assert.Equal(40m, points.Sum(p => p.Area));
    }

    [Fact]
    public void Build_MultiPoint_CountMismatchOrMissing_RejectsPlace()
    {
        var plan = DesisSpacePlanner.Build(
        [
            Place(1, "HAZ.250 TEST 5 adet (A - B - C)", contract: 1),
            Place(2, "HAZ.234 TEST TABELASI", contract: 2)
        ]);

        Assert.Empty(plan.Spaces);
        Assert.Equal(2, plan.Report.Count(r => r.Category == DesisReportCategory.Rejected));
        Assert.Empty(plan.LeafKeysByContract);
    }

    [Fact]
    public void Build_NonListedCode_IsNotSplitEvenIfNameHasCount()
    {
        var plan = DesisSpacePlanner.Build([Place(1, "HAZ.001 3 ADET TEST", contract: 1)]);

        Assert.DoesNotContain(plan.Spaces, s => s.Depth == 3);
    }

    [Fact]
    public void MultiPointCodes_AreTheEightFixedInventoryCodes()
        => Assert.Equal(8, DesisConstants.MultiPointCodes.Count);

    [Theory]
    [InlineData("189", 8, "23.63,23.63,23.63,23.63,23.62,23.62,23.62,23.62")]
    [InlineData("10", 3, "3.34,3.33,3.33")]
    [InlineData("100.01", 3, "33.34,33.34,33.33")]
    public void SplitEvenly_DistributesCentsToFirstParts(string total, int count, string expected)
    {
        var parts = DesisSpacePlanner.SplitEvenly(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), count);

        Assert.Equal(expected, string.Join(',', parts.Select(p => p.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))));
    }

    [Fact]
    public void SplitRent_PutsCentRemainderOnLastPart()
    {
        var parts = DesisSpacePlanner.SplitRent(100.01m, 3);

        Assert.Equal(new[] { 33.33m, 33.33m, 33.35m }, parts);
        Assert.Equal(100.01m, parts.Sum());
    }
}
