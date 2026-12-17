using KiraTakip.Domain.Common;
using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Pricing;

public static class ReferenceRateInputRules
{
    public const decimal KdvMin = 0m;
    public const decimal KdvMax = 100m;
    public const int MonthMin = 1;
    public const int MonthMax = 12;
    public const int ValueDecimalPlaces = 4;

    public static bool IsValidType(ReferenceRateType type) => FieldRules.IsDefinedEnum(type);

    public static bool IsValidMonth(int month) => month is >= MonthMin and <= MonthMax;

    public static bool IsValidKdvValue(decimal value) => value is >= KdvMin and <= KdvMax;

    public static bool FitsColumn(decimal value) => Math.Abs(value) <= 99999.9999m;

    public static bool HasValidScale(decimal value) => decimal.Round(value, ValueDecimalPlaces) == value;
}
