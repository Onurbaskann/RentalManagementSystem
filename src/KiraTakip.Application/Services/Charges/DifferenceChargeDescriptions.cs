namespace KiraTakip.Services.Charges;

public static class DifferenceChargeDescriptions
{
    public const string Extension = "Uzatma farkı";
    public const string TufeIncrease = "TÜFE artış farkı";

    public static readonly IReadOnlyList<string> All = [Extension, TufeIncrease];
}
