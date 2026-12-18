using System.Reflection;
using KiraTakip.ExcelAktarim;
using KiraTakip.ExcelAktarim.Desis;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class DesisReaderTests
{
    private static readonly string[] AllHeaders = typeof(DesisHeaders)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral)
        .Select(f => (string)f.GetRawConstantValue()!)
        .Reverse()
        .ToArray();

    private static IReadOnlyList<ExcelRow> Sheet(IReadOnlyDictionary<string, string>? values = null, string[]? headers = null)
    {
        var header = headers ?? AllHeaders;
        var rows = new List<ExcelRow>
        {
            new(1, ["Başlık"]),
            new(2, []),
            new(3, []),
            new(4, header)
        };
        if (values is not null)
            rows.Add(new ExcelRow(5, header.Select(h => values.TryGetValue(h, out var v) ? v : string.Empty).ToArray()));
        return rows;
    }

    [Fact]
    public void Read_FindsColumnsByHeaderName_RegardlessOfOrderAndHeaderRowIndex()
    {
        var contract = new Dictionary<string, string>
        {
            [DesisHeaders.RecordId] = "7",
            [DesisHeaders.StartDate] = "2020-03-15",
            [DesisHeaders.EndDate] = "45000",
            [DesisHeaders.BaseRent] = "1.250,50",
            [DesisHeaders.PaymentPeriod] = "3 Aylık",
            [DesisHeaders.Status] = "Etkin"
        };

        var book = DesisReader.Read(sheet => sheet == DesisSheets.Contracts ? Sheet(contract) : Sheet());

        var row = Assert.Single(book.Contracts);
        Assert.Equal(7, row.Id);
        Assert.Equal(new DateTime(2020, 3, 15), row.StartDate);
        Assert.Equal(new DateTime(2023, 3, 15), row.EndDate);
        Assert.Equal(1250.50m, row.BaseRent);
        Assert.Empty(book.Tenants);
    }

    [Fact]
    public void Read_TenderColumns_OptionalAndReportedByName()
    {
        var place = new Dictionary<string, string>
        {
            [DesisHeaders.RecordId] = "3",
            [DesisHeaders.ContractId] = "9",
            [DesisHeaders.TenderDate] = "2020-01-01",
            [DesisHeaders.NotaryBasis] = "gizli-deger"
        };
        var book = DesisReader.Read(sheet => sheet == DesisSheets.Places ? Sheet(place) : Sheet());

        var lines = DesisImportRules.TenderReport(book.Places);

        var line = Assert.Single(lines);
        Assert.Equal(DesisReportCategory.Excluded, line.Category);
        Assert.Equal(DesisReportTopic.Tender, line.Topic);
        Assert.Contains(DesisHeaders.TenderDate, line.Message);
        Assert.Contains(DesisHeaders.NotaryBasis, line.Message);
        Assert.DoesNotContain("gizli-deger", line.Message);
        Assert.DoesNotContain(DesisHeaders.StampTax, line.Message);
    }

    [Fact]
    public void Read_WithoutTenderHeaders_DoesNotThrow()
    {
        var headers = AllHeaders.Except(DesisHeaders.TenderColumns).ToArray();

        var book = DesisReader.Read(sheet => Sheet(new Dictionary<string, string> { [DesisHeaders.RecordId] = "1" }, headers));

        Assert.Empty(DesisImportRules.TenderReport(book.Places));
    }

    [Fact]
    public void Read_MissingRequiredHeader_Throws()
    {
        var headers = AllHeaders.Where(h => h != DesisHeaders.BaseRent).ToArray();

        var ex = Assert.Throws<InvalidDataException>(() => DesisReader.Read(sheet => Sheet(headers: headers)));

        Assert.Contains(DesisHeaders.BaseRent, ex.Message);
    }

    [Theory]
    [InlineData("1234.5", 1234.5)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("12,5", 12.5)]
    public void ParseDecimal_HandlesMixedSeparators(string text, double expected)
        => Assert.Equal((decimal)expected, DesisValue.ParseDecimal(text));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    public void ParseDecimal_ReturnsNull_ForEmptyOrInvalid(string text)
        => Assert.Null(DesisValue.ParseDecimal(text));

    [Theory]
    [InlineData("15.03.2020", 2020, 3, 15)]
    [InlineData("2020-03-15T00:00:00", 2020, 3, 15)]
    [InlineData("45000", 2023, 3, 15)]
    public void ParseDate_AcceptsSerialIsoAndTurkishFormats(string text, int y, int m, int d)
        => Assert.Equal(new DateTime(y, m, d), DesisValue.ParseDate(text));

    [Theory]
    [InlineData("Mart", 3)]
    [InlineData("3", 3)]
    [InlineData("Aralık", 12)]
    public void ParseMonth_AcceptsNumberAndTurkishName(string text, int expected)
        => Assert.Equal(expected, DesisValue.ParseMonth(text));

    [Fact]
    public void RentChangeParser_ReadsIncreasesFromJson()
    {
        var json = "{\"yerNumarasi\":\"x\",\"excelSatiri\":4,\"tufeArtislari\":[{\"on\":\"2023-10-31\",\"reference\":\"09.2023\",\"percent\":\"55.300000\"}]}";

        var increases = DesisRentChangeParser.Parse(json, out var error);

        Assert.Null(error);
        var item = Assert.Single(increases);
        Assert.Equal(new DateTime(2023, 10, 31), item.On);
        Assert.Equal((2023, 9), (item.ReferenceYear, item.ReferenceMonth));
        Assert.Equal(55.3m, item.Percent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"tufeArtislari\":[]}")]
    public void RentChangeParser_EmptyListOrText_ReturnsNoIncreases(string json)
    {
        Assert.Empty(DesisRentChangeParser.Parse(json, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData("{bozuk")]
    [InlineData("{\"tufeArtislari\":[{\"on\":\"x\",\"reference\":\"09.2023\",\"percent\":\"1\"}]}")]
    public void RentChangeParser_InvalidContent_ReportsError(string json)
    {
        Assert.Empty(DesisRentChangeParser.Parse(json, out var error));
        Assert.NotNull(error);
    }
}
