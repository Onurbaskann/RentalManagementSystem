using System.Globalization;

namespace KiraTakip.ExcelAktarim.Desis;

public static class DesisSheets
{
    public const string Contracts = "Sözleşmeler";
    public const string Tenants = "Kiracı ve İletişim";
    public const string Places = "Taşınmaz ve İhale";
    public const string Charges = "Tahakkuklar";
    public const string Payments = "Tahsilatlar";
    public const string Allocations = "Ödeme Dağılımı";
    public const string Attachments = "Belgeler";
    public const string RentChanges = "Kira Değişiklikleri";
    public const string CpiRates = "TÜFE Oranları";
}

public static class DesisHeaders
{
    public const string RecordId = "Kayıt ID";
    public const string ContractId = "Sözleşme ID";
    public const string PlaceCode = "Yer kodu";
    public const string PlaceName = "Yer adı";
    public const string Title = "Kiracı / resmî unvan";
    public const string Status = "Durum";
    public const string PaymentPeriod = "Kira ödeme dönemi";
    public const string BaseRent = "Baz kira bedeli";
    public const string Currency = "Para birimi";
    public const string SignDate = "Sözleşme imza tarihi";
    public const string DeliveryDate = "Yer teslim tarihi";
    public const string StartDate = "Kira başlangıcı";
    public const string EndDate = "Kira bitişi";
    public const string PerformanceBond = "Kesin teminat";
    public const string TaxNo = "Vergi / T.C. kimlik no";
    public const string TerminationDate = "Fesih tarihi";
    public const string PayDay = "Ödeme günü";
    public const string Description = "Açıklama";
    public const string Notes = "Notlar";
    public const string HoldReason = "Otomatik tahakkuku bekletme nedeni";
    public const string TaxOffice = "Vergi dairesi";
    public const string Email = "Kiracı e-postası";
    public const string Phone = "Kiracı telefonu";
    public const string Address = "Adres";
    public const string Ownership = "Mülkiyet";
    public const string PlaceType = "Taşınmaz türü";
    public const string Pafta = "Pafta";
    public const string Ada = "Ada";
    public const string Parsel = "Parsel";
    public const string OpenArea = "Açık alan (m²)";
    public const string ClosedArea = "Kapalı alan (m²)";
    public const string RentExVat = "KDV hariç kira";
    public const string VatRate = "KDV oranı (%)";
    public const string ChargeType = "Tahakkuk türü";
    public const string ChargeTitle = "Başlık";
    public const string PeriodStart = "Dönem başlangıcı";
    public const string PeriodEnd = "Dönem bitişi";
    public const string AccrualDate = "Tahakkuk tarihi";
    public const string DueDate = "Vade tarihi";
    public const string Net = "Net tutar";
    public const string Vat = "KDV tutarı";
    public const string Total = "Toplam tutar";
    public const string Remaining = "Kalan anapara";
    public const string PaymentDate = "Ödeme tarihi";
    public const string Amount = "Tutar";
    public const string PaymentMethod = "Ödeme yöntemi";
    public const string PaymentReference = "Banka / dekont referansı";
    public const string PaymentId = "Tahsilat ID";
    public const string ChargeId = "Tahakkuk ID";
    public const string DataScope = "Veri kapsamı";
    public const string Operation = "İlgili işlem";
    public const string DocumentType = "Belge türü";
    public const string FileName = "Özgün dosya adı";
    public const string ZipPath = "ZIP içindeki dosya yolu";
    public const string FileSize = "Dosya boyutu (bayt)";
    public const string FileSha256 = "Dosyanın SHA-256 değeri";
    public const string SourceTable = "Kaynak tablo";
    public const string SourceRecordId = "Kaynak kayıt ID";
    public const string FileCheck = "Dosya kontrolü";
    public const string CalculationDate = "Hesap tarihi";
    public const string ChangeDetails = "Değişiklik ayrıntıları";
    public const string Year = "Yıl";
    public const string Month = "Ay";
    public const string CpiRate = "12 aylık ortalama TÜFE (%)";
    public const string Active = "Etkin";
    public const string TenderMethod = "İhale usulü";
    public const string TenderMethodOther = "Diğer ihale usulü";
    public const string TenderEstimatedRent = "Muhammen yıllık bedel";
    public const string TenderTemporaryBond = "Geçici teminat";
    public const string StampTax = "Damga vergisi";
    public const string DecisionStamp = "Karar pulu";
    public const string TenderDate = "İhale tarihi";
    public const string AnnouncementRequired = "İlan gerekli";
    public const string NotaryRequired = "Noter gerekli";
    public const string NotaryBasis = "Noter karar dayanağı";

    public static readonly IReadOnlyList<string> TenderColumns =
    [
        TenderMethod, TenderMethodOther, TenderEstimatedRent, TenderTemporaryBond, StampTax, DecisionStamp,
        TenderDate, AnnouncementRequired, NotaryRequired, NotaryBasis
    ];
}

public sealed record DesisContractRow(
    int RowNumber, int? Id, string PlaceCode, string PlaceName, string Status, string PaymentPeriod,
    decimal? BaseRent, string Currency, DateTime? SignDate, DateTime? DeliveryDate, DateTime? StartDate,
    DateTime? EndDate, decimal? PerformanceBond, string TaxNo, DateTime? TerminationDate, string PayDay,
    string HoldReason, string Description = "");

public sealed record DesisTenantRow(
    int RowNumber, int? ContractId, string Title, string TaxNo, string TaxOffice, string Email, string Phone,
    string Address);

public sealed record DesisPlaceRow(
    int RowNumber, int? RecordId, int? ContractId, string PlaceCode, string PlaceName, string Ownership,
    string PlaceType, string Pafta, string Ada, string Parsel, decimal? OpenArea, decimal? ClosedArea,
    decimal? RentExVat, decimal? VatRate, string PaymentPeriod, IReadOnlyList<string>? FilledTenderColumns = null,
    string Notes = "");

public sealed record DesisTufeIncreaseRow(DateTime On, int ReferenceYear, int ReferenceMonth, decimal Percent);

public sealed record DesisRentChangeRow(
    int RowNumber, int? RecordId, int? ContractId, IReadOnlyList<DesisTufeIncreaseRow> Increases, string? ParseError);

public sealed record DesisChargeRow(
    int RowNumber, int? RecordId, int? ContractId, string ChargeType, string Status, DateTime? PeriodStart,
    DateTime? PeriodEnd, DateTime? DueDate, decimal? Net, decimal? Vat, decimal? Total, decimal? Remaining);

public sealed record DesisPaymentRow(
    int RowNumber, int? RecordId, int? ContractId, DateTime? PaymentDate, decimal? Amount, string Status,
    string Method);

public sealed record DesisAllocationRow(
    int RowNumber, int? RecordId, int? ContractId, int? PaymentId, int? ChargeId, decimal? Amount);

public sealed record DesisAttachmentRow(
    int RowNumber, int? ContractId, int? PaymentId, int? ChargeId, string DocumentType, string FileName,
    string ZipPath, long? Size, string Sha256, string Check);

public sealed record DesisCpiRateRow(int RowNumber, int? Year, int? Month, decimal? Percent, bool? Active);

public sealed class DesisWorkbook
{
    public IReadOnlyList<DesisContractRow> Contracts { get; init; } = [];
    public IReadOnlyList<DesisTenantRow> Tenants { get; init; } = [];
    public IReadOnlyList<DesisPlaceRow> Places { get; init; } = [];
    public IReadOnlyList<DesisChargeRow> Charges { get; init; } = [];
    public IReadOnlyList<DesisPaymentRow> Payments { get; init; } = [];
    public IReadOnlyList<DesisAllocationRow> Allocations { get; init; } = [];
    public IReadOnlyList<DesisAttachmentRow> Attachments { get; init; } = [];
    public IReadOnlyList<DesisRentChangeRow> RentChanges { get; init; } = [];
    public IReadOnlyList<DesisCpiRateRow> CpiRates { get; init; } = [];
}

public static class DesisValue
{
    private const int MaxSerialDate = 2958465;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF",
        "dd.MM.yyyy", "dd.MM.yyyy HH:mm:ss", "d.M.yyyy", "dd/MM/yyyy"
    ];

    private static readonly string[] MonthNames =
        ["OCAK", "ŞUBAT", "MART", "NİSAN", "MAYIS", "HAZİRAN", "TEMMUZ", "AĞUSTOS", "EYLÜL", "EKİM", "KASIM", "ARALIK"];

    public static string Normalize(string? header)
        => string.Join(' ', (header ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToUpper(Turkish);

    public static decimal? ParseDecimal(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value)) return null;

        var comma = value.LastIndexOf(',');
        var dot = value.LastIndexOf('.');
        if (comma >= 0 && dot >= 0)
            value = comma > dot ? value.Replace(".", string.Empty).Replace(',', '.') : value.Replace(",", string.Empty);
        else if (comma >= 0)
            value = value.Replace(',', '.');

        return decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : null;
    }

    public static int? ParseInt(string? text)
    {
        var number = ParseDecimal(text);
        return number is { } n && n == decimal.Truncate(n) && n is >= int.MinValue and <= int.MaxValue ? (int)n : null;
    }

    public static DateTime? ParseDate(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value)) return null;

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
        {
            return serial is >= 1 and <= MaxSerialDate
                ? new DateTime(1899, 12, 30).AddDays(Math.Floor(serial))
                : null;
        }

        return DateTime.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.Date
            : null;
    }

    public static bool? ParseBool(string? text)
    {
        var value = Normalize(text);
        if (value.Length == 0) return null;
        if (value is "EVET" or "E" or "TRUE" or "1" or "DOĞRU" or "ETKİN" or "YES") return true;
        if (value is "HAYIR" or "H" or "FALSE" or "0" or "YANLIŞ" or "PASİF" or "NO") return false;
        return null;
    }

    public static int? ParseMonth(string? text)
    {
        var number = ParseInt(text);
        if (number is >= 1 and <= 12) return number;

        var index = Array.IndexOf(MonthNames, Normalize(text));
        return index >= 0 ? index + 1 : null;
    }
}

public static class DesisRentChangeParser
{
    private const string IncreasesProperty = "tufeArtislari";
    private const string OnProperty = "on";
    private const string ReferenceProperty = "reference";
    private const string PercentProperty = "percent";

    public static IReadOnlyList<DesisTufeIncreaseRow> Parse(string? json, out string? error)
    {
        error = null;
        var result = new List<DesisTufeIncreaseRow>();
        if (string.IsNullOrWhiteSpace(json)) return result;

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object
                || !doc.RootElement.TryGetProperty(IncreasesProperty, out var list)
                || list.ValueKind != System.Text.Json.JsonValueKind.Array)
                return result;

            foreach (var item in list.EnumerateArray())
            {
                var on = DesisValue.ParseDate(Text(item, OnProperty));
                var reference = Text(item, ReferenceProperty).Split('.');
                var percent = DesisValue.ParseDecimal(Text(item, PercentProperty));
                if (on is null || percent is null || reference.Length != 2
                    || DesisValue.ParseInt(reference[0]) is not { } month || DesisValue.ParseInt(reference[1]) is not { } year)
                {
                    error = "TÜFE artış kaydı okunamadı.";
                    return [];
                }

                result.Add(new DesisTufeIncreaseRow(on.Value, year, month, percent.Value));
            }
        }
        catch (System.Text.Json.JsonException)
        {
            error = "Değişiklik ayrıntıları JSON olarak okunamadı.";
            return [];
        }

        return result;
    }

    private static string Text(System.Text.Json.JsonElement item, string name)
        => item.ValueKind == System.Text.Json.JsonValueKind.Object && item.TryGetProperty(name, out var value)
            ? value.ToString()
            : string.Empty;
}

internal sealed class DesisTable
{
    private const int HeaderSearchRows = 10;

    private readonly Dictionary<string, int> _index;

    private DesisTable(Dictionary<string, int> index, IReadOnlyList<ExcelRow> dataRows)
    {
        _index = index;
        DataRows = dataRows;
    }

    public IReadOnlyList<ExcelRow> DataRows { get; }

    public static DesisTable Create(string sheet, IReadOnlyList<ExcelRow> rows, IReadOnlyCollection<string> required)
    {
        var needed = required.Select(DesisValue.Normalize).ToList();
        for (var i = 0; i < Math.Min(rows.Count, HeaderSearchRows); i++)
        {
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var c = 0; c < rows[i].Cells.Count; c++)
            {
                var key = DesisValue.Normalize(rows[i].Cells[c]);
                if (key.Length > 0) index.TryAdd(key, c);
            }

            if (needed.All(index.ContainsKey))
                return new DesisTable(index, rows.Skip(i + 1).Where(r => r.Cells.Any(c => c.Length > 0)).ToList());
        }

        var best = rows.Take(HeaderSearchRows)
            .Select(r => r.Cells.Select(DesisValue.Normalize).ToHashSet(StringComparer.Ordinal))
            .OrderByDescending(h => needed.Count(h.Contains))
            .FirstOrDefault() ?? [];
        var missing = required.Where(h => !best.Contains(DesisValue.Normalize(h))).ToList();
        throw new InvalidDataException($"'{sheet}' sayfasında beklenen sütun başlıkları bulunamadı: {string.Join("; ", missing)}");
    }

    public string Text(ExcelRow row, string header)
        => _index.TryGetValue(DesisValue.Normalize(header), out var column) && column < row.Cells.Count
            ? row.Cells[column]
            : string.Empty;
}

public static class DesisReader
{
    public static DesisWorkbook Read(string path)
        => Read(sheet => XlsxReader.Read(path, sheet));

    public static DesisWorkbook Read(Func<string, IReadOnlyList<ExcelRow>> sheetSource)
    {
        return new DesisWorkbook
        {
            Contracts = ReadContracts(sheetSource),
            Tenants = ReadTenants(sheetSource),
            Places = ReadPlaces(sheetSource),
            Charges = ReadCharges(sheetSource),
            Payments = ReadPayments(sheetSource),
            Allocations = ReadAllocations(sheetSource),
            Attachments = ReadAttachments(sheetSource),
            RentChanges = ReadRentChanges(sheetSource),
            CpiRates = ReadCpiRates(sheetSource)
        };
    }

    private static IReadOnlyList<T> Map<T>(
        Func<string, IReadOnlyList<ExcelRow>> source, string sheet, string[] required, Func<DesisTable, ExcelRow, T> map)
    {
        var table = DesisTable.Create(sheet, source(sheet), required);
        return table.DataRows.Select(r => map(table, r)).ToList();
    }

    private static IReadOnlyList<DesisContractRow> ReadContracts(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.Contracts,
            [DesisHeaders.RecordId, DesisHeaders.PlaceCode, DesisHeaders.PaymentPeriod, DesisHeaders.BaseRent,
             DesisHeaders.StartDate, DesisHeaders.EndDate, DesisHeaders.Status],
            (t, r) => new DesisContractRow(
                r.Number,
                DesisValue.ParseInt(t.Text(r, DesisHeaders.RecordId)),
                t.Text(r, DesisHeaders.PlaceCode),
                t.Text(r, DesisHeaders.PlaceName),
                t.Text(r, DesisHeaders.Status),
                t.Text(r, DesisHeaders.PaymentPeriod),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.BaseRent)),
                t.Text(r, DesisHeaders.Currency),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.SignDate)),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.DeliveryDate)),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.StartDate)),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.EndDate)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.PerformanceBond)),
                t.Text(r, DesisHeaders.TaxNo),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.TerminationDate)),
                t.Text(r, DesisHeaders.PayDay),
                t.Text(r, DesisHeaders.HoldReason),
                t.Text(r, DesisHeaders.Description)));

    private static IReadOnlyList<DesisTenantRow> ReadTenants(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.Tenants,
            [DesisHeaders.ContractId, DesisHeaders.Title, DesisHeaders.TaxNo, DesisHeaders.TaxOffice,
             DesisHeaders.Email, DesisHeaders.Phone, DesisHeaders.Address],
            (t, r) => new DesisTenantRow(
                r.Number,
                DesisValue.ParseInt(t.Text(r, DesisHeaders.ContractId)),
                t.Text(r, DesisHeaders.Title),
                t.Text(r, DesisHeaders.TaxNo),
                t.Text(r, DesisHeaders.TaxOffice),
                t.Text(r, DesisHeaders.Email),
                t.Text(r, DesisHeaders.Phone),
                t.Text(r, DesisHeaders.Address)));

    private static IReadOnlyList<DesisPlaceRow> ReadPlaces(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.Places,
            [DesisHeaders.RecordId, DesisHeaders.ContractId, DesisHeaders.PlaceCode, DesisHeaders.PlaceName,
             DesisHeaders.Ownership, DesisHeaders.PlaceType, DesisHeaders.Pafta, DesisHeaders.Ada,
             DesisHeaders.Parsel, DesisHeaders.OpenArea, DesisHeaders.ClosedArea, DesisHeaders.RentExVat,
             DesisHeaders.VatRate],
            (t, r) => new DesisPlaceRow(
                r.Number,
                DesisValue.ParseInt(t.Text(r, DesisHeaders.RecordId)),
                DesisValue.ParseInt(t.Text(r, DesisHeaders.ContractId)),
                t.Text(r, DesisHeaders.PlaceCode),
                t.Text(r, DesisHeaders.PlaceName),
                t.Text(r, DesisHeaders.Ownership),
                t.Text(r, DesisHeaders.PlaceType),
                t.Text(r, DesisHeaders.Pafta),
                t.Text(r, DesisHeaders.Ada),
                t.Text(r, DesisHeaders.Parsel),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.OpenArea)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.ClosedArea)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.RentExVat)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.VatRate)),
                t.Text(r, DesisHeaders.PaymentPeriod),
                DesisHeaders.TenderColumns.Where(h => t.Text(r, h).Trim().Length > 0).ToList(),
                t.Text(r, DesisHeaders.Notes)));

    private static IReadOnlyList<DesisChargeRow> ReadCharges(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.Charges,
            [DesisHeaders.RecordId, DesisHeaders.ContractId, DesisHeaders.ChargeType, DesisHeaders.Status,
             DesisHeaders.PeriodStart, DesisHeaders.PeriodEnd, DesisHeaders.DueDate, DesisHeaders.Net,
             DesisHeaders.Vat, DesisHeaders.Total, DesisHeaders.Remaining],
            (t, r) => new DesisChargeRow(
                r.Number,
                DesisValue.ParseInt(t.Text(r, DesisHeaders.RecordId)),
                DesisValue.ParseInt(t.Text(r, DesisHeaders.ContractId)),
                t.Text(r, DesisHeaders.ChargeType),
                t.Text(r, DesisHeaders.Status),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.PeriodStart)),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.PeriodEnd)),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.DueDate)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.Net)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.Vat)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.Total)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.Remaining))));

    private static IReadOnlyList<DesisPaymentRow> ReadPayments(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.Payments,
            [DesisHeaders.RecordId, DesisHeaders.ContractId, DesisHeaders.PaymentDate, DesisHeaders.Amount,
             DesisHeaders.Status, DesisHeaders.PaymentMethod],
            (t, r) => new DesisPaymentRow(
                r.Number,
                DesisValue.ParseInt(t.Text(r, DesisHeaders.RecordId)),
                DesisValue.ParseInt(t.Text(r, DesisHeaders.ContractId)),
                DesisValue.ParseDate(t.Text(r, DesisHeaders.PaymentDate)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.Amount)),
                t.Text(r, DesisHeaders.Status),
                t.Text(r, DesisHeaders.PaymentMethod)));

    private static IReadOnlyList<DesisAllocationRow> ReadAllocations(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.Allocations,
            [DesisHeaders.RecordId, DesisHeaders.ContractId, DesisHeaders.PaymentId, DesisHeaders.ChargeId,
             DesisHeaders.Amount],
            (t, r) => new DesisAllocationRow(
                r.Number,
                DesisValue.ParseInt(t.Text(r, DesisHeaders.RecordId)),
                DesisValue.ParseInt(t.Text(r, DesisHeaders.ContractId)),
                DesisValue.ParseInt(t.Text(r, DesisHeaders.PaymentId)),
                DesisValue.ParseInt(t.Text(r, DesisHeaders.ChargeId)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.Amount))));

    private static IReadOnlyList<DesisAttachmentRow> ReadAttachments(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.Attachments,
            [DesisHeaders.ContractId, DesisHeaders.PaymentId, DesisHeaders.ChargeId, DesisHeaders.DocumentType,
             DesisHeaders.FileName, DesisHeaders.ZipPath, DesisHeaders.FileSize, DesisHeaders.FileSha256,
             DesisHeaders.FileCheck],
            (t, r) => new DesisAttachmentRow(
                r.Number,
                DesisValue.ParseInt(t.Text(r, DesisHeaders.ContractId)),
                DesisValue.ParseInt(t.Text(r, DesisHeaders.PaymentId)),
                DesisValue.ParseInt(t.Text(r, DesisHeaders.ChargeId)),
                t.Text(r, DesisHeaders.DocumentType),
                t.Text(r, DesisHeaders.FileName),
                t.Text(r, DesisHeaders.ZipPath),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.FileSize)) is { } size ? (long)size : null,
                t.Text(r, DesisHeaders.FileSha256),
                t.Text(r, DesisHeaders.FileCheck)));

    private static IReadOnlyList<DesisRentChangeRow> ReadRentChanges(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.RentChanges,
            [DesisHeaders.RecordId, DesisHeaders.ContractId, DesisHeaders.ChangeDetails],
            (t, r) =>
            {
                var increases = DesisRentChangeParser.Parse(t.Text(r, DesisHeaders.ChangeDetails), out var error);
                return new DesisRentChangeRow(
                    r.Number,
                    DesisValue.ParseInt(t.Text(r, DesisHeaders.RecordId)),
                    DesisValue.ParseInt(t.Text(r, DesisHeaders.ContractId)),
                    increases,
                    error);
            });

    private static IReadOnlyList<DesisCpiRateRow> ReadCpiRates(Func<string, IReadOnlyList<ExcelRow>> source)
        => Map(source, DesisSheets.CpiRates,
            [DesisHeaders.Year, DesisHeaders.Month, DesisHeaders.CpiRate, DesisHeaders.Active],
            (t, r) => new DesisCpiRateRow(
                r.Number,
                DesisValue.ParseInt(t.Text(r, DesisHeaders.Year)),
                DesisValue.ParseMonth(t.Text(r, DesisHeaders.Month)),
                DesisValue.ParseDecimal(t.Text(r, DesisHeaders.CpiRate)),
                DesisValue.ParseBool(t.Text(r, DesisHeaders.Active))));
}
