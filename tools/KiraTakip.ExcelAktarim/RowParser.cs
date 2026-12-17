using System.Globalization;

namespace KiraTakip.ExcelAktarim;

public sealed record ParsedRow(
    int RowNumber,
    BuildingDef Building,
    FloorDef Floor,
    SpaceKind Kind,
    string Address,
    string Code,
    decimal? TotalGross,
    decimal? Rentable,
    string Firm,
    string Phone,
    CategoryDef? Category,
    string? SpaceSkipReason);

public sealed record FirmRow(int RowNumber, string Firm, string Phone, CategoryDef? Category);

public sealed record SkippedRow(int RowNumber, string Reason);

public sealed class ParseResult
{
    public List<ParsedRow> Rows { get; } = [];
    public List<FirmRow> FirmRows { get; } = [];
    public List<SkippedRow> Skipped { get; } = [];
    public List<string> Warnings { get; } = [];
    public int DataRowCount { get; set; }
}

public static class RowParser
{
    private static readonly (int Column, string Keyword)[] ExpectedHeaders =
    [
        (ImportConstants.ColBuilding, "BINA"),
        (ImportConstants.ColFloor, "KAT"),
        (ImportConstants.ColType, "TIP"),
        (ImportConstants.ColAddress, "ADRES"),
        (ImportConstants.ColUnitNo, "NO"),
        (ImportConstants.ColTotalGross, "TOPLAM"),
        (ImportConstants.ColRentableGross, "KIRALANACAK"),
        (ImportConstants.ColFirm, "FIRMA"),
        (ImportConstants.ColPhone, "TELEFON"),
        (ImportConstants.ColTenantCategory, "KIRACI")
    ];

    public static string NormalizeHeader(string text)
    {
        var upper = text.ToUpper(CultureInfo.GetCultureInfo("tr-TR"));
        var chars = upper.Select(c => c switch
        {
            'İ' => 'I',
            'Ş' => 'S',
            'Ğ' => 'G',
            'Ü' => 'U',
            'Ö' => 'O',
            'Ç' => 'C',
            _ => c
        });
        return string.Concat(chars.Where(char.IsLetterOrDigit));
    }

    public static void ValidateHeader(ExcelRow header)
    {
        var problems = new List<string>();
        foreach (var (column, keyword) in ExpectedHeaders)
        {
            var text = column < header.Cells.Count ? header.Cells[column] : string.Empty;
            if (!NormalizeHeader(text).Contains(keyword, StringComparison.Ordinal))
                problems.Add($"kolon {column}: beklenen '{keyword}' içeren başlık, bulunan '{text}'");
        }

        if (problems.Count > 0)
            throw new InvalidDataException("Beklenmeyen başlık satırı: " + string.Join("; ", problems));
    }

    public static ParseResult Parse(IReadOnlyList<ExcelRow> rows)
    {
        var result = new ParseResult();
        if (rows.Count == 0)
            throw new InvalidDataException("Sayfa boş.");

        ValidateHeader(rows[0]);

        foreach (var row in rows.Skip(1))
        {
            if (row.Cells.All(string.IsNullOrWhiteSpace)) continue;
            result.DataRowCount++;
            ParseRow(row, result);
        }

        return result;
    }

    public static decimal RoundArea(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static bool TryParseNumber(string text, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!decimal.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return false;
        value = RoundArea(parsed);
        return true;
    }

    private static string Cell(ExcelRow row, int column)
        => column < row.Cells.Count ? row.Cells[column].Trim() : string.Empty;

    private static void ParseRow(ExcelRow row, ParseResult result)
    {
        var buildingText = Cell(row, ImportConstants.ColBuilding);
        var floorText = Cell(row, ImportConstants.ColFloor);
        var typeText = Cell(row, ImportConstants.ColType);
        var categoryText = Cell(row, ImportConstants.ColTenantCategory);
        var code = string.Concat(Cell(row, ImportConstants.ColUnitNo).Where(c => !char.IsWhiteSpace(c)));

        CategoryDef? category = null;
        if (categoryText.Length > 0)
        {
            category = ImportRules.FindCategory(categoryText);
            if (category is null)
                result.Warnings.Add($"Satır {row.Number}: bilinmeyen kiracı tipi '{categoryText}', kategori '{ImportConstants.MissingMarker}' olarak alındı.");
        }

        var firm = Cell(row, ImportConstants.ColFirm);
        var phone = Cell(row, ImportConstants.ColPhone);
        if (firm.Length > 0)
            result.FirmRows.Add(new FirmRow(row.Number, firm, phone, category));

        var building = ImportRules.FindBuilding(buildingText);
        if (building is null) { Skip(result, row, $"Bilinmeyen bina: '{buildingText}'"); return; }

        var floor = ImportRules.FindFloor(floorText);
        if (floor is null) { Skip(result, row, $"Bilinmeyen kat: '{floorText}'"); return; }

        if (!ImportRules.ExcelTypes.TryGetValue(typeText, out var kind))
        { Skip(result, row, $"Bilinmeyen bağımsız bölüm tipi: '{typeText}'"); return; }

        if (code.Length == 0) { Skip(result, row, "Bağımsız bölüm no boş"); return; }

        string? skipReason = ImportRules.FindExcludedReason(building, floor, code);

        decimal? rentable = null;
        var rentableText = Cell(row, ImportConstants.ColRentableGross);
        if (skipReason is null)
        {
            if (!TryParseNumber(rentableText, out var parsedRentable))
                skipReason = rentableText.Length == 0
                    ? "KİRALANACAK BRÜT M2 boş"
                    : $"KİRALANACAK BRÜT M2 sayı değil: '{rentableText}'";
            else if (parsedRentable <= 0)
                skipReason = "KİRALANACAK BRÜT M2 sıfır veya negatif";
            else
                rentable = parsedRentable;
        }

        decimal? total = TryParseNumber(Cell(row, ImportConstants.ColTotalGross), out var parsedTotal) ? parsedTotal : null;

        if (skipReason is not null)
            result.Skipped.Add(new SkippedRow(row.Number, skipReason));

        result.Rows.Add(new ParsedRow(
            row.Number, building, floor, kind,
            Cell(row, ImportConstants.ColAddress), code, total, rentable,
            firm, phone, category, skipReason));
    }

    private static void Skip(ParseResult result, ExcelRow row, string reason)
        => result.Skipped.Add(new SkippedRow(row.Number, reason));
}
