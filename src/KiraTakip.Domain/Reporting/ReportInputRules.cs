namespace KiraTakip.Domain.Reporting;

public static class ReportInputRules
{
    public const int YearMin = 2000;
    public const int YearMax = 2100;

    public static bool IsValidYear(int year) => year >= YearMin && year <= YearMax;
}
