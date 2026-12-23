using System.Globalization;

namespace KiraTakip.Domain.Charges;

public static class BillingPeriodLabel
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    public static string Format(DateTime periodStart, DateTime periodEnd, int periodMonths)
    {
        var sameMonth = periodStart.Year == periodEnd.Year && periodStart.Month == periodEnd.Month;
        return periodMonths > 1 || (periodMonths == 1 && !sameMonth)
            ? $"{periodStart.ToString("dd.MM.yyyy", TurkishCulture)} – {periodEnd.ToString("dd.MM.yyyy", TurkishCulture)}"
            : periodStart.ToString("MMMM yyyy", TurkishCulture);
    }

    public static string AmountCaption(int periodMonths, string monthlyCaption = "Aylık")
        => periodMonths > 1 ? $"Dönem bedeli ({periodMonths} ay)" : monthlyCaption;
}
