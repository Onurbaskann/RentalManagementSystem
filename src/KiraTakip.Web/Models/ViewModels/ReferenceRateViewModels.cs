using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

public class ReferenceRateIndexViewModel
{
    public ReferenceRateType? RateType { get; set; }
    public List<ReferenceRateDto> Items { get; set; } = new();
}

public class ReferenceRateFormViewModel
{
    public int? Id { get; set; }
    public ReferenceRateType RateType { get; set; } = ReferenceRateType.Kdv;
    public int? Year { get; set; }
    public int? Month { get; set; }
    public decimal Value { get; set; }
}

public static class ReferenceRateDisplay
{
    private static readonly string[] MonthNames =
        ["Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"];

    public static string Type(ReferenceRateType type) => type switch
    {
        ReferenceRateType.Kdv => "KDV",
        ReferenceRateType.TufeOrtalama12 => "12 Aylık Ortalama TÜFE",
        _ => type.ToString()
    };

    public static string Period(int? year, int? month)
        => year is { } y && month is >= 1 and <= 12 ? $"{MonthNames[month.Value - 1]} {y}" : "-";

    public static IReadOnlyList<string> Months => MonthNames;
}
