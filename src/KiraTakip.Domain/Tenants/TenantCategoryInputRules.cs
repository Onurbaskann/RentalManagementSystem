using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Tenants;

public static class TenantCategoryInputRules
{
    public const int NameMaxLength = 100;
    public const int OrderMin = 1;
    public const int CodeMaxLength = CategoryColumnLimits.CodeMaxLength;

    public static bool IsNameProvided(string? name) => FieldRules.IsRequired(name);

    public static bool IsNameWithinLimit(string? name) => FieldRules.IsWithinMaxLength(name, NameMaxLength);

    public static bool IsValidOrder(int order) => order >= OrderMin;
}
