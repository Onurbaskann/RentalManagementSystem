using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KiraTakip.Models.Enums;

namespace KiraTakip.ExcelAktarim.Desis;

// İrtifak/inşaat özel düzenindeki sözleşmelerin açıklaması (Onur, 2026-12-21). Başlık yok; yalnız sistemde başka yerde görünmeyen bilgi.
// DESİS notlarından yalnız kalıbı bilinen parçalar alınır (dosya no, evrak satırları); serbest metin ve kişi bilgisi aktarılmaz.
public static partial class DesisSpecialLeaseDescription
{
    public const string ActivationSentence = "Sözleşme ve harita doğrulaması sonrası etkinleştirilmelidir.";
    public const string FirstDueRuleMarker = "İlk son ödeme tarihi yer teslim tarihidir";

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public sealed record EvrakEntry(DateTime Date, string Number, string? Mark);

    public static string Build(
        DesisSpecialContract special,
        DateTime start,
        DateTime end,
        BillingPeriod period,
        decimal baseRent,
        decimal vatPercent,
        string contractDescription,
        string placeNotes)
    {
        var words = PeriodWords.For(period);
        var paragraphs = new List<string>
        {
            "DESİS'te bu sözleşme \"irtifak/inşaat özel düzeni\" olarak işaretliydi. DESİS bu sözleşme için hiç borç oluşturmamış, borçlandırmayı ilgili birim yapıyordu. Bu yüzden DESİS'te bu sözleşmeye ait borç ya da ödeme kaydı yoktur.",
            $"Aktarımda sözleşmenin başından ({D(start)}) sonuna ({D(end)}) kadar {words.Each} için borç oluşturuldu. {words.PastCap} borçları ödenmemiş görünür. {words.InThese} yapılan ödemeler ilgili birimden öğrenilip tahsilat olarak girilmelidir.",
            $"{words.AllCap} DESİS'teki güncel bedelle hesaplandı: {M(baseRent)} TL + %{vatPercent.ToString("0.##", Tr)} KDV ({words.Per}). DESİS'te bedelin yıllar içindeki değişimi yoktur; {words.InPast} daha düşük bedel uygulanmış olabilir. {words.PastCap} tutarları ilgili birimle karşılaştırılmalıdır. Sözleşmede TÜFE artışı kapalıdır."
        };

        if (special.Commission is { } commission)
        {
            paragraphs.Add(
                $"DESİS'e göre {D(commission.From)} – {D(commission.To)} arası ({commission.Days} gün) için Takdir Komisyonu {M(commission.Amount)} TL + KDV kullanım bedeli tespit etmiştir. " +
                $"Bu bedel kira borçlarından ayrı olarak \"{DesisConstants.CommissionChargeTypeName}\" türünde tek bir manuel borç şeklinde eklendi (vade {D(commission.DueDate)}). " +
                "Bu dönemin kira borçları da sözleşme bedeliyle ayrıca oluşturuldu; bu dönemde sözleşme bedelinin de uygulanıp uygulanmadığı ilgili birimle kontrol edilmelidir.");
        }

        var notes = BuildNotes(special, period, contractDescription, placeNotes);
        if (notes.Length > 0)
            paragraphs.Add("DESİS'teki notlar: " + notes);

        return string.Join("\n\n", paragraphs);
    }

    private static string BuildNotes(DesisSpecialContract special, BillingPeriod period, string contractDescription, string placeNotes)
    {
        var parts = new List<string>();
        var file = FileNumberRegex().Match(contractDescription);
        if (file.Success)
        {
            var exVat = contractDescription.Contains("KDV hariç", StringComparison.OrdinalIgnoreCase) ? ", bedel KDV hariçtir" : string.Empty;
            parts.Add($"İdari kiralama dosyası no {file.Groups[1].Value}{exVat}.");
        }

        if (contractDescription.Contains(ActivationSentence, StringComparison.Ordinal))
            parts.Add($"\"{ActivationSentence}\"");

        if (special.BlockCount is { } blocks)
            parts.Add($"Kayıtta {blocks} blok vardır; bloklar tek kayıtta tutulmuş, bedel bloklara bölünmemiştir.");

        if (placeNotes.Contains(FirstDueRuleMarker, StringComparison.Ordinal) && FirstDueRegex().Match(placeNotes) is { Success: true } due
            && TryDate(due.Groups[1].Value, out var firstDue))
        {
            parts.Add($"İlk vade yer teslim tarihidir ({D(firstDue)}), sonraki vadeler {PeriodWords.For(period).Repeat} aynı gündür.");
        }

        var evrak = ParseEvrak(placeNotes);
        if (evrak.Count > 0)
            parts.Add("Evrak kayıtları: " + string.Join(", ", evrak.Select(FormatEvrak)) + ".");

        return string.Join(" ", parts);
    }

    public static IReadOnlyList<EvrakEntry> ParseEvrak(string notes)
    {
        var list = new List<EvrakEntry>();
        foreach (Match match in EvrakRegex().Matches(notes))
        {
            if (!TryDate(match.Groups["date"].Value, out var date)) continue;
            var prefix = match.Groups["e"].Success ? "E." : string.Empty;
            var markText = match.Groups["mark"].Value;
            string? mark = markText.Length == 0
                ? null
                : markText.StartsWith("g", StringComparison.OrdinalIgnoreCase) ? "güncel" : "iptal edildi";
            list.Add(new EvrakEntry(date, prefix + match.Groups["no"].Value, mark));
        }

        return list.OrderBy(e => e.Date).ToList();
    }

    private static string FormatEvrak(EvrakEntry e)
        => $"{D(e.Date)} {e.Number}" + (e.Mark is null ? string.Empty : $" ({e.Mark})");

    private static bool TryDate(string text, out DateTime date)
        => DateTime.TryParseExact(text.Replace('/', '.'), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static string D(DateTime date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string M(decimal amount) => amount.ToString("N2", Tr);

    private sealed record PeriodWords(string Each, string PastCap, string InThese, string AllCap, string InPast, string Per, string Repeat)
    {
        public static PeriodWords For(BillingPeriod period) => period switch
        {
            BillingPeriod.Yearly => new("her yıl", "Geçmiş yılların", "Bu yıllarda", "Tüm yıllar", "geçmiş yıllarda", "yıllık", "her yıl"),
            BillingPeriod.Quarterly => new("her 3 aylık dönem", "Geçmiş dönemlerin", "Bu dönemlerde", "Tüm dönemler", "geçmiş dönemlerde", "3 aylık dönem başına", "3 ayda bir"),
            _ => new("her ay", "Geçmiş ayların", "Bu aylarda", "Tüm aylar", "geçmiş aylarda", "aylık", "her ay")
        };
    }

    [GeneratedRegex(@"#(\d+)")]
    private static partial Regex FileNumberRegex();

    [GeneratedRegex(@"İlk vade:\s*(\d{2}[./]\d{2}[./]\d{4})")]
    private static partial Regex FirstDueRegex();

    // Satırın tamamı "tarih - evrak no [işaret]" olmalı. Öneksiz numara 5–8 hane: telefon ve yıl evrak sayılmaz.
    [GeneratedRegex(
        @"^[ \t]*(?<date>\d{2}[./]\d{2}[./]\d{4})[ \t]*-[ \t]*(?:(?<e>E\.)(?<no>\d+)|(?<no>\d{5,8}))(?:[ \t]*-?[ \t]*(?<mark>[iİ]ptal ed[iİ]ld[iİ]|güncel))?[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EvrakRegex();
}
