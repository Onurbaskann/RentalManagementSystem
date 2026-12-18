using System.Globalization;
using System.Text;

namespace KiraTakip.ExcelAktarim.Desis;

public static class DesisReportWriter
{
    public const string MappingFile = "esleme.csv";
    public const string DifferencesFile = "fark-raporu.csv";
    public const string RejectedFile = "reddedilenler.csv";
    public const string ExcludedFile = "aktarilmayanlar.csv";
    public const string UnloadedDocumentsFile = "yuklenmeyen-belgeler.csv";
    public const string TruncatedFile = "kisaltilanlar.csv";
    public const string PlaceholderTenantsFile = "yer-tutucu-kiracilar.csv";
    public const string DistrictAssumptionFile = "bornova-varsayimi.csv";
    public const string UnknownAreaFile = "m2-bilinmiyor.csv";
    public const string EndedFile = "ended-yapilanlar.csv";
    public const string UnapprovedPaymentsFile = "onaysiz-odemeler.csv";
    public const string OtherFile = "diger-bilgiler.csv";

    private const char Separator = ';';
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public static IReadOnlyList<string> Write(string outDirectory, DesisRunResult result)
    {
        Directory.CreateDirectory(outDirectory);

        var lines = result.PlannerReport.ToList();
        var rejected = lines.Where(l => l.Category == DesisReportCategory.Rejected).ToList();
        var rest = lines.Where(l => l.Category != DesisReportCategory.Rejected).ToList();
        var truncated = rest.Where(l => l.Topic == DesisReportTopic.Truncated).ToList();
        var placeholder = rest.Where(l => l.Topic == DesisReportTopic.PlaceholderTenant).ToList();
        var unknownArea = rest.Where(l => l.Topic == DesisReportTopic.AreaUnknown).ToList();
        var district = rest.Where(l => l.Topic is DesisReportTopic.DistrictAssumed or DesisReportTopic.MultiDistrict).ToList();
        var special = rest.Where(l => l.Topic is DesisReportTopic.Truncated or DesisReportTopic.PlaceholderTenant
            or DesisReportTopic.AreaUnknown or DesisReportTopic.DistrictAssumed or DesisReportTopic.MultiDistrict).ToHashSet();
        var remaining = rest.Where(l => !special.Contains(l)).ToList();
        var excluded = remaining.Where(l => l.Category == DesisReportCategory.Excluded).ToList();
        var other = remaining.Where(l => l.Category is not (DesisReportCategory.Excluded or DesisReportCategory.Difference)).ToList();
        var differences = remaining.Where(l => l.Category == DesisReportCategory.Difference)
            .Concat(result.Differences).ToList();

        var files = new List<(string Name, string Content)>
        {
            (MappingFile, Csv(["Tür", "DESİS ID", "Sistem ID", "Not"],
                result.Mappings.Select(m => new[] { MappingKindName(m.Kind), m.DesisId, m.SystemId, m.Note ?? string.Empty }))),
            (DifferencesFile, LineCsv(differences)),
            (RejectedFile, Csv(["Kayıt", "Neden"],
                result.RejectedLeases.Select(r => new[] { r.ContractId.ToString(CultureInfo.InvariantCulture), r.Reason })
                    .Concat(rejected.Select(l => new[] { l.Subject, l.Message })))),
            (ExcludedFile, LineCsv(excluded)),
            (UnloadedDocumentsFile, Csv(["Sözleşme", "Dosya", "Neden"],
                result.UnloadedDocuments.Select(d => new[] { d.ContractId.ToString(CultureInfo.InvariantCulture), d.FileName, d.Reason }))),
            (TruncatedFile, LineCsv(truncated)),
            (PlaceholderTenantsFile, LineCsv(placeholder)),
            (DistrictAssumptionFile, LineCsv(district)),
            (UnknownAreaFile, LineCsv(unknownArea)),
            (EndedFile, Csv(["Sözleşme", "Neden"],
                result.EndedLeases.Select(e => new[] { e.ContractId.ToString(CultureInfo.InvariantCulture), e.Reason }))),
            (UnapprovedPaymentsFile, Csv(["Sözleşme", "Ödeme", "Tutar", "Neden"],
                result.UnapprovedPayments.Select(p => new[]
                {
                    p.ContractId.ToString(CultureInfo.InvariantCulture), p.PaymentRef,
                    p.Amount.ToString("0.00", CultureInfo.InvariantCulture), p.Reason
                }))),
            (OtherFile, LineCsv(other))
        };

        var paths = new List<string>();
        foreach (var (name, content) in files)
        {
            var path = Path.Combine(outDirectory, name);
            File.WriteAllText(path, content, Utf8);
            paths.Add(path);
        }

        return paths;
    }

    public static void WriteMappingFile(string outDirectory, IEnumerable<DesisMapping> mappings)
    {
        Directory.CreateDirectory(outDirectory);
        File.WriteAllText(Path.Combine(outDirectory, MappingFile), Csv(["Tür", "DESİS ID", "Sistem ID", "Not"],
            mappings.Select(m => new[] { MappingKindName(m.Kind), m.DesisId, m.SystemId, m.Note ?? string.Empty })), Utf8);
    }

    public static string Summary(DesisRunResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("DESİS AKTARIM ÖZETİ");
        foreach (var kind in Enum.GetValues<DesisMappingKind>())
            sb.AppendLine($"Eşlenen {MappingKindName(kind).ToLowerInvariant()}: {result.Mappings.Count(m => m.Kind == kind)}");
        sb.AppendLine($"Reddedilen sözleşme: {result.RejectedLeases.Count}");
        sb.AppendLine($"Fark satırı: {result.Differences.Count + result.PlannerReport.Count(l => l.Category == DesisReportCategory.Difference)}");
        sb.AppendLine($"Yüklenmeyen belge: {result.UnloadedDocuments.Count}");
        sb.AppendLine($"Onaysız bırakılan ödeme: {result.UnapprovedPayments.Count}");
        sb.AppendLine($"Ended yapılan sözleşme: {result.EndedLeases.Count}");
        foreach (var category in Enum.GetValues<DesisReportCategory>())
            sb.AppendLine($"Planlayıcı satırı ({category}): {result.PlannerReport.Count(l => l.Category == category)}");
        return sb.ToString();
    }

    public static string MappingKindName(DesisMappingKind kind) => kind switch
    {
        DesisMappingKind.Space => "Yer",
        DesisMappingKind.Tenant => "Kiracı",
        DesisMappingKind.Lease => "Sözleşme",
        DesisMappingKind.Payment => "Ödeme",
        DesisMappingKind.Document => "Belge",
        _ => kind.ToString()
    };

    private static string LineCsv(IEnumerable<DesisReportLine> lines) =>
        Csv(["Kategori", "Konu", "Açıklama"], lines.Select(l => new[] { l.Category.ToString(), l.Subject, l.Message }));

    private static string Csv(IReadOnlyList<string> header, IEnumerable<string[]> rows)
    {
        var sb = new StringBuilder();
        AppendRow(sb, header);
        foreach (var row in rows)
            AppendRow(sb, row);
        return sb.ToString();
    }

    private static void AppendRow(StringBuilder sb, IReadOnlyList<string> cells)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0)
                sb.Append(Separator);
            sb.Append(Escape(cells[i]));
        }

        sb.Append("\r\n");
    }

    private static string Escape(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            && !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            value = "'" + value;
        if (value.IndexOfAny([Separator, '"', '\r', '\n']) < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
