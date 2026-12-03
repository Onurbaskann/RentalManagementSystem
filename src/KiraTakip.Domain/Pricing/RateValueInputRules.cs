using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Pricing;

public static class RateValueInputRules
{
    public const decimal UnitValueMin = 0m;
    public const decimal UnitValueMax = 99_999_999_999_999.99m;
    public const int UnitValueDecimals = 2;
    public const decimal UnitValueStep = 0.01m;
    public const string InvalidUnitValueMessage = "Birim değer 0 ile 99.999.999.999.999,99 arasında ve en fazla 2 ondalıklı olmalıdır.";

    public static decimal RoundForInput(decimal unitValue)
        => Math.Round(unitValue, UnitValueDecimals, MidpointRounding.AwayFromZero);

    public static bool IsValidUnitValue(decimal unitValue)
        => FieldRules.IsInRange(unitValue, UnitValueMin, UnitValueMax)
            && FieldRules.HasAtMostDecimals(unitValue, UnitValueDecimals);
}
