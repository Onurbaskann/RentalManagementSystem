using KiraTakip.ExcelAktarim.Desis;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class DesisSpecialLeaseDescriptionTests
{
    private const string ContractText = "İdari kiralama dosyası #9001. KDV hariç kaynak bedeli. " + DesisSpecialLeaseDescription.ActivationSentence;

    private const string PlaceNotes =
        "01.01.2026 onaylı Excel aktarımı; kaynak satır 9. " + DesisSpecialLeaseDescription.FirstDueRuleMarker +
        "; sonraki vadeler aynı tarihe kira dönemi kadar ay eklenerek hesaplanır. İlk vade: 10.02.2018.\n" +
        "Excel J9 açıklaması: Test:\n" +
        "Etiket:14/10/2022 serbest not\n" +
        "06.08.2024-E.300\n" +
        "04/08/2022-E.200-iptal edildi\n" +
        "05/08/2020-E.100\n" +
        "04.08.2025-E.400 GÜNCEL\n" +
        "21.01.2026-2850500\n" +
        "12.03.2021 - 05001112233 telefon notu\n" +
        "01.01.2020 - 2021 arası\n" +
        "Not 03.03.2021-E.999 satır içinde\n" +
        "07.07.2023-E.700 İPTAL EDİLDİ\n" +
        "10.02.2018 - 16.04.2019 arası serbest metin";

    private static string Build(DesisSpecialContract special, BillingPeriod period = BillingPeriod.Yearly)
        => DesisSpecialLeaseDescription.Build(
            special, new DateTime(2018, 2, 10), new DateTime(2040, 2, 9), period, 1_234_567.8m, 20m, ContractText, PlaceNotes);

    [Fact]
    public void ParseEvrak_SortsByDate_KeepsMarks_IgnoresFreeTextAndDateRanges()
    {
        var entries = DesisSpecialLeaseDescription.ParseEvrak(PlaceNotes);

        Assert.Equal(
            ["E.100", "E.200", "E.700", "E.300", "E.400", "2850500"],
            entries.Select(e => e.Number).ToArray());
        Assert.Equal("iptal edildi", entries[1].Mark);
        Assert.Equal("iptal edildi", entries[2].Mark);
        Assert.Equal("güncel", entries[4].Mark);
        Assert.Null(entries[0].Mark);
        Assert.Equal(new DateTime(2020, 8, 5), entries[0].Date);
    }

    [Fact]
    public void Build_Yearly_HasNoHeadingsAndWritesAmountsDatesAndNotes()
    {
        var text = Build(new DesisSpecialContract(9));

        Assert.DoesNotContain("DESİS'ten aktarıldı", text);
        Assert.DoesNotContain("#", text);
        Assert.Contains("(10.02.2018) sonuna (09.02.2040) kadar her yıl için borç oluşturuldu", text);
        Assert.Contains("1.234.567,80 TL + %20 KDV (yıllık)", text);
        Assert.Contains("Sözleşmede TÜFE artışı kapalıdır.", text);
        Assert.Contains("İdari kiralama dosyası no 9001, bedel KDV hariçtir.", text);
        Assert.Contains($"\"{DesisSpecialLeaseDescription.ActivationSentence}\"", text);
        Assert.Contains("İlk vade yer teslim tarihidir (10.02.2018), sonraki vadeler her yıl aynı gündür.", text);
        Assert.Contains(
            "Evrak kayıtları: 05.08.2020 E.100, 04.08.2022 E.200 (iptal edildi), 07.07.2023 E.700 (iptal edildi), 06.08.2024 E.300, 04.08.2025 E.400 (güncel), 21.01.2026 2850500.",
            text);
        Assert.DoesNotContain("Etiket", text);
        Assert.DoesNotContain("Takdir Komisyonu", text);
        Assert.DoesNotContain("blok", text);
        Assert.Equal(4, text.Split("\n\n").Length);
    }

    [Fact]
    public void Build_Quarterly_UsesPeriodWording()
    {
        var text = Build(new DesisSpecialContract(9), BillingPeriod.Quarterly);

        Assert.Contains("her 3 aylık dönem için borç oluşturuldu", text);
        Assert.Contains("Tüm dönemler DESİS'teki güncel bedelle hesaplandı", text);
        Assert.Contains("(3 aylık dönem başına)", text);
        Assert.Contains("sonraki vadeler 3 ayda bir aynı gündür", text);
    }

    [Fact]
    public void Build_WithCommissionAndBlocks_AddsSeparateParagraphAndNote()
    {
        var commission = new DesisCommissionCharge(
            1_000.5m, new DateTime(2018, 2, 10), new DateTime(2018, 2, 19), new DateTime(2018, 2, 19));
        var text = Build(new DesisSpecialContract(9, BlockCount: 3, Commission: commission));

        Assert.Equal(10, commission.Days);
        Assert.Contains("10.02.2018 – 19.02.2018 arası (10 gün) için Takdir Komisyonu 1.000,50 TL + KDV", text);
        Assert.Contains($"\"{DesisConstants.CommissionChargeTypeName}\" türünde tek bir manuel borç", text);
        Assert.Contains("(vade 19.02.2018)", text);
        Assert.Contains("Kayıtta 3 blok vardır", text);
        Assert.Equal(5, text.Split("\n\n").Length);
    }

    [Fact]
    public void Build_EmptySourceTexts_OmitsNotesParagraph()
    {
        var text = DesisSpecialLeaseDescription.Build(
            new DesisSpecialContract(9), new DateTime(2018, 2, 10), new DateTime(2040, 2, 9),
            BillingPeriod.Yearly, 10m, 20m, string.Empty, string.Empty);

        Assert.DoesNotContain("DESİS'teki notlar", text);
        Assert.Equal(3, text.Split("\n\n").Length);
    }

    [Fact]
    public void SpecialContracts_Contract111_HasCommissionOf819Days()
    {
        var commission = DesisConstants.SpecialContracts[111].Commission!;

        Assert.Equal(819, commission.Days);
        Assert.Equal(382_350.15m, commission.Amount);
        Assert.Equal(new DateTime(2019, 4, 16), commission.DueDate);
        Assert.DoesNotContain(113, DesisConstants.SpecialContracts.Keys);
        Assert.Contains(113, DesisConstants.ExcludedSpecialContracts);
    }
}
