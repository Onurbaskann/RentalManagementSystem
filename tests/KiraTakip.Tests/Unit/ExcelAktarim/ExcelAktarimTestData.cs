using KiraTakip.ExcelAktarim;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

internal static class ExcelAktarimTestData
{
    public const string IbniSina = "İbni Sina (A Blok)";
    public const string AliKuscu = "Ali Kuşçu (B Blok)";
    public const string PiriReis = "Piri Reis (Konteyner)";

    private static readonly string[] Header =
    [
        "BİNA", "KAT", "BAĞIMSIZ BÖLÜM TİPİ", "ADRES", "İÇ KAPI NO", "BAĞIMSIZ BÖLÜM NO",
        "BODRUM M2", "ZEMİN M2", "ASMA M2", "TERAS M2", "TOPLAM BRÜT M2", "KİRALANACAK BRÜT M2",
        "FİRMA ADI", "DOLULUK", "SÖZLEŞME DURUMU", "REZERVE NOTU", "SORUMLU KİŞİ", "TELEFON",
        "KİRACI TİPİ", "AKADEMİSYEN ORANI"
    ];

    public static ExcelRow HeaderRow() => new(1, Header);

    public static ExcelRow Row(
        int number,
        string building,
        string floor,
        string code,
        string rentable,
        string type = "Ofis",
        string address = "Test Adres 1",
        string total = "",
        string firm = "",
        string phone = "",
        string tenantCategory = "")
    {
        var cells = new string[20];
        Array.Fill(cells, string.Empty);
        cells[0] = building;
        cells[1] = floor;
        cells[2] = type;
        cells[3] = address;
        cells[5] = code;
        cells[10] = total;
        cells[11] = rentable;
        cells[12] = firm;
        cells[17] = phone;
        cells[18] = tenantCategory;
        return new ExcelRow(number, cells);
    }

    public static ImportPlan Plan(params ExcelRow[] dataRows)
        => ImportPlan.Create([HeaderRow(), .. dataRows]);

    public static ParseResult Parse(params ExcelRow[] dataRows)
        => RowParser.Parse([HeaderRow(), .. dataRows]);

    public static PlannedSpace Find(ImportPlan plan, string fullCode)
        => plan.Spaces.All.Single(s => s.FullCode == fullCode);
}
