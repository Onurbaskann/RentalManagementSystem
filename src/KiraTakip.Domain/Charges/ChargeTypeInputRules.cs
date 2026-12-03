using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Charges;

public static class ChargeTypeInputRules
{
    public const int NameMaxLength = 100;
    public const int CodeMaxLength = 100;
    public const int SortOrderMin = 1;

    public static bool IsNameProvided(string? name) => FieldRules.IsRequired(name);

    public static bool IsNameWithinLimit(string? name) => FieldRules.IsWithinMaxLength(name, NameMaxLength);

    public static bool IsValidSortOrder(int sortOrder) => sortOrder >= SortOrderMin;
}
