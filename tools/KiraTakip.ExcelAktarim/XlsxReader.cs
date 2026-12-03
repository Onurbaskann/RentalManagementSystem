using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace KiraTakip.ExcelAktarim;

public sealed record ExcelRow(int Number, IReadOnlyList<string> Cells);

public static class XlsxReader
{
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static IReadOnlyList<ExcelRow> Read(string path, string sheetName)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Read(stream, sheetName);
    }

    public static IReadOnlyList<ExcelRow> Read(Stream stream, string sheetName)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var shared = ReadSharedStrings(zip);
        var sheetPath = ResolveSheetPath(zip, sheetName);
        var sheet = LoadXml(zip, sheetPath) ?? throw new InvalidDataException($"Sayfa dosyası okunamadı: {sheetPath}");

        var rows = new List<ExcelRow>();
        var sequence = 0;
        foreach (var rowElement in sheet.Descendants().Where(e => e.Name.LocalName == "row"))
        {
            sequence++;
            var number = int.TryParse(rowElement.Attribute("r")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? n
                : sequence;

            var cells = new Dictionary<int, string>();
            var max = ImportConstants.ColumnCount - 1;
            foreach (var cell in rowElement.Elements().Where(e => e.Name.LocalName == "c"))
            {
                var column = ColumnIndex(cell.Attribute("r")?.Value);
                if (column < 0) continue;
                cells[column] = CellText(cell, shared).Trim();
                max = Math.Max(max, column);
            }

            var list = new string[max + 1];
            for (var i = 0; i <= max; i++)
                list[i] = cells.TryGetValue(i, out var text) ? text : string.Empty;
            rows.Add(new ExcelRow(number, list));
        }

        return rows;
    }

    public static int ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return -1;
        var index = 0;
        var letters = 0;
        foreach (var ch in reference)
        {
            if (ch is >= 'A' and <= 'Z') index = index * 26 + (ch - 'A' + 1);
            else if (ch is >= 'a' and <= 'z') index = index * 26 + (ch - 'a' + 1);
            else break;
            letters++;
        }

        return letters == 0 ? -1 : index - 1;
    }

    private static string CellText(XElement cell, IReadOnlyList<string> shared)
    {
        var type = cell.Attribute("t")?.Value;
        if (type == "inlineStr")
            return string.Concat(cell.Descendants().Where(IsText).Select(e => e.Value));

        var value = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? string.Empty;
        if (type == "s")
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                && index >= 0 && index < shared.Count
                ? shared[index]
                : string.Empty;
        }

        return value;
    }

    private static bool IsText(XElement e)
        => e.Name.LocalName == "t" && !e.Ancestors().Any(a => a.Name.LocalName == "rPh");

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var doc = LoadXml(zip, "xl/sharedStrings.xml");
        if (doc is null) return [];

        return doc.Descendants()
            .Where(e => e.Name.LocalName == "si")
            .Select(si => string.Concat(si.Descendants().Where(IsText).Select(t => t.Value)))
            .ToList();
    }

    private static string ResolveSheetPath(ZipArchive zip, string sheetName)
    {
        var workbook = LoadXml(zip, "xl/workbook.xml") ?? throw new InvalidDataException("xl/workbook.xml bulunamadı.");
        var sheet = workbook.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "sheet" && e.Attribute("name")?.Value == sheetName)
            ?? throw new InvalidDataException($"'{sheetName}' sayfası bulunamadı.");

        var relationId = sheet.Attribute(RelNs + "id")?.Value
            ?? throw new InvalidDataException($"'{sheetName}' sayfasının ilişki kimliği yok.");
        var rels = LoadXml(zip, "xl/_rels/workbook.xml.rels") ?? throw new InvalidDataException("workbook.xml.rels bulunamadı.");
        var target = rels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" && e.Attribute("Id")?.Value == relationId)
            ?.Attribute("Target")?.Value
            ?? throw new InvalidDataException($"'{sheetName}' sayfasının hedef dosyası bulunamadı.");

        return target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
    }

    private static XDocument? LoadXml(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path);
        if (entry is null) return null;
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
