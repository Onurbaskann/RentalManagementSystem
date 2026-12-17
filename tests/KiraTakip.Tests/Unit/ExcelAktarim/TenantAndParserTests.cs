using System.IO.Compression;
using System.Text;
using KiraTakip.ExcelAktarim;
using static KiraTakip.Tests.Unit.ExcelAktarim.ExcelAktarimTestData;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class TenantAndParserTests
{
    [Theory]
    [InlineData("Örnek Yazılım A.Ş.", "ÖRNEKYAZILIMAŞ")]
    [InlineData("  örnek   yazılım a.ş ", "ÖRNEKYAZILIMAŞ")]
    [InlineData("iş-ortağı Ltd.Şti.", "İŞORTAĞILTDŞTİ")]
    public void NormalizeFirm_IgnoresCaseSpacesAndPunctuation(string name, string expected)
        => Assert.Equal(expected, TenantPlanner.NormalizeFirm(name));

    [Fact]
    public void SameFirmWithDifferentSpellings_BecomesOneTenant_WithVariantsRecorded()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "1", "10", firm: "Örnek Yazılım A.Ş."),
            Row(3, AliKuscu, "Zemin", "2", "10", firm: "ÖRNEK YAZILIM AŞ"),
            Row(4, AliKuscu, "Zemin", "3", "10", firm: "Başka Firma"));

        Assert.Equal(2, plan.Tenants.Tenants.Count);
        var tenant = plan.Tenants.Tenants[0];
        Assert.Equal("Örnek Yazılım A.Ş.", tenant.Name);
        Assert.Equal(new[] { "ÖRNEK YAZILIM AŞ" }, tenant.MergedVariants.ToArray());
        Assert.Equal(new[] { 2, 3 }, tenant.SourceRows.ToArray());
    }

    [Theory]
    [InlineData("GİRİŞİMCİ", "GIRISIMCI", "Girişimci")]
    [InlineData("kuluçka", "KULUCKA", "Kuluçka")]
    [InlineData("TİCARİ", "TICARI", "Ticari")]
    [InlineData("", ImportConstants.MissingCategoryCode, ImportConstants.MissingMarker)]
    public void CategoryMapping_MapsExcelValueToCategory(string excelValue, string code, string name)
    {
        var plan = Plan(Row(2, AliKuscu, "Zemin", "1", "10", firm: "Firma X", tenantCategory: excelValue));

        var category = Assert.Single(plan.Tenants.Tenants).Category;
        Assert.Equal(code, category.Code);
        Assert.Equal(name, category.Name);
    }

    [Fact]
    public void DifferentTenantCategories_TakeFirstFilledAndWarn()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "1", "10", firm: "Firma X"),
            Row(3, AliKuscu, "Zemin", "2", "10", firm: "Firma X", tenantCategory: "TİCARİ"),
            Row(4, AliKuscu, "Zemin", "3", "10", firm: "Firma X", tenantCategory: "KULUÇKA"));

        Assert.Equal("TICARI", Assert.Single(plan.Tenants.Tenants).Category.Code);
        Assert.Contains(plan.Tenants.Warnings, w => w.Contains("farklı kiracı tipleri"));
    }

    [Fact]
    public void Phone_UsesFirstFilledWithoutSpaces_OtherwiseMissingMarker()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "1", "10", firm: "Firma X"),
            Row(3, AliKuscu, "Zemin", "2", "10", firm: "Firma X", phone: "0 232 000 00 00"),
            Row(4, AliKuscu, "Zemin", "3", "10", firm: "Firma Y"));

        Assert.Equal("02320000000", plan.Tenants.Tenants[0].Phone);
        Assert.Equal(ImportConstants.MissingMarker, plan.Tenants.Tenants[1].Phone);
    }

    [Fact]
    public void EmailForTenantNo_UsesInvalidDomain()
        => Assert.Equal("eksik-KRC-000007@aktarim.invalid", TenantPlanner.EmailFor("KRC-000007"));

    [Fact]
    public void RentableAreaEmptyOrZero_SkipsRowButKeepsFirm()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "1", "", firm: "Firma X"),
            Row(3, AliKuscu, "Zemin", "2", "0"),
            Row(4, AliKuscu, "Zemin", "3", "-4"),
            Row(5, AliKuscu, "Zemin", "4", "12"));

        Assert.Equal(new[] { 2, 3, 4 }, plan.Skipped.Select(s => s.RowNumber).ToArray());
        Assert.Single(plan.Spaces.All, s => s.Role == PlannedRole.Unit);
        Assert.Equal("Firma X", Assert.Single(plan.Tenants.Tenants).Name);
    }

    [Fact]
    public void UnknownValues_SkipRowWithReason()
    {
        var parse = Parse(
            Row(2, "Bilinmeyen Bina", "Zemin", "1", "10"),
            Row(3, AliKuscu, "9. Kat", "1", "10"),
            Row(4, AliKuscu, "Zemin", "1", "10", type: "Salon"),
            Row(5, AliKuscu, "Zemin", "1", "10", tenantCategory: "DİĞER"),
            Row(6, AliKuscu, "Zemin", "", "10"));
        Assert.Single(parse.Rows);

        Assert.Equal(new[] { 2, 3, 4, 6 }, parse.Skipped.Select(s => s.RowNumber).ToArray());
        Assert.Equal(5, parse.Rows.Single().RowNumber);
    }

    [Fact]
    public void UnknownTenantCategory_KeepsSpaceAndTenant_WithMissingCategoryAndWarning()
    {
        var plan = Plan(Row(2, AliKuscu, "Zemin", "1", "10", firm: "Firma X", tenantCategory: "DİĞER"));

        Assert.Empty(plan.Skipped);
        Assert.Single(plan.Spaces.All, s => s.Role == PlannedRole.Unit);
        Assert.Equal(ImportConstants.MissingCategoryCode, Assert.Single(plan.Tenants.Tenants).Category.Code);
        Assert.Contains(plan.Parse.Warnings, w => w.Contains("bilinmeyen kiracı tipi"));
    }

    [Fact]
    public void RowsSkippedForSpaceReasons_StillProduceTenants()
    {
        var plan = Plan(
            Row(2, "Bilinmeyen Bina", "Zemin", "1", "10", firm: "Firma A", phone: "111", tenantCategory: "TİCARİ"),
            Row(3, AliKuscu, "9. Kat", "1", "10", firm: "Firma B"),
            Row(4, AliKuscu, "Zemin", "1", "10", type: "Salon", firm: "Firma C"),
            Row(5, AliKuscu, "Zemin", "", "10", firm: "Firma D"));

        Assert.Equal(new[] { 2, 3, 4, 5 }, plan.Skipped.Select(s => s.RowNumber).ToArray());
        Assert.Empty(plan.Spaces.All);
        Assert.Equal(new[] { "Firma A", "Firma B", "Firma C", "Firma D" }, plan.Tenants.Tenants.Select(t => t.Name).ToArray());
        Assert.Equal("TICARI", plan.Tenants.Tenants[0].Category.Code);
        Assert.Equal("111", plan.Tenants.Tenants[0].Phone);
    }

    [Fact]
    public void BlankTenantCategory_WarnsOncePerFirm()
    {
        var plan = Plan(
            Row(2, AliKuscu, "Zemin", "1", "10", firm: "Firma X"),
            Row(3, AliKuscu, "Zemin", "2", "10", firm: "Firma X"));

        Assert.Single(plan.Tenants.Warnings, w => w.Contains("KİRACI TİPİ boş"));
    }

    [Fact]
    public void BlankRows_AreIgnoredAndNotReported()
    {
        var parse = Parse(Row(2, "", "", "", "", type: "", address: ""), Row(3, AliKuscu, "Zemin", "1", "10"));

        Assert.Equal(1, parse.DataRowCount);
        Assert.Empty(parse.Skipped);
    }

    [Fact]
    public void Areas_AreParsedInvariantAndRoundedToTwoDecimals()
    {
        var parse = Parse(Row(2, AliKuscu, "Zemin", "1", "12.3456", total: "99.994"));

        var row = Assert.Single(parse.Rows);
        Assert.Equal(12.35m, row.Rentable);
        Assert.Equal(99.99m, row.TotalGross);
    }

    [Fact]
    public void UnexpectedHeader_Throws()
    {
        var cells = HeaderRow().Cells.ToArray();
        cells[11] = "BAŞKA KOLON";

        Assert.Throws<InvalidDataException>(() => RowParser.Parse([new ExcelRow(1, cells)]));
    }

    [Fact]
    public void XlsxReader_ReadsSharedStringsNumbersAndSparseCells()
    {
        using var stream = BuildWorkbook();

        var rows = XlsxReader.Read(stream, "Sayfa1");

        Assert.Equal(2, rows.Count);
        Assert.Equal("Metin", rows[0].Cells[0]);
        Assert.Equal("1234.5", rows[1].Cells[2]);
        Assert.Equal(string.Empty, rows[1].Cells[1]);
        Assert.Equal("Satır", rows[1].Cells[3]);
        Assert.Equal(ImportConstants.ColumnCount, rows[1].Cells.Count);
    }

    [Theory]
    [InlineData("A1", 0)]
    [InlineData("Z9", 25)]
    [InlineData("AA3", 26)]
    [InlineData("T12", 19)]
    public void ColumnIndex_ParsesReferences(string reference, int expected)
        => Assert.Equal(expected, XlsxReader.ColumnIndex(reference));

    private static MemoryStream BuildWorkbook()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "xl/workbook.xml",
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                "<sheets><sheet name=\"Sayfa1\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add(zip, "xl/_rels/workbook.xml.rels",
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Add(zip, "xl/sharedStrings.xml",
                "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                "<si><t>Metin</t></si><si><r><t>Sat</t></r><r><t>ır</t></r></si></sst>");
            Add(zip, "xl/worksheets/sheet1.xml",
                "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c></row>" +
                "<row r=\"2\"><c r=\"C2\"><v>1234.5</v></c><c r=\"D2\" t=\"s\"><v>1</v></c></row>" +
                "</sheetData></worksheet>");
        }

        stream.Position = 0;
        return stream;
    }

    private static void Add(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
