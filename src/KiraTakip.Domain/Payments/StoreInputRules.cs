using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Payments;

public static class StoreInputRules
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 500;
    public const int CodeMaxLength = 100;
    public const int MerchantIdMaxLength = 200;
    public const int MerchantUserMaxLength = 200;
    public const int MerchantPasswordMaxLength = 1000;

    public static bool IsNameProvided(string? name) => FieldRules.IsRequired(name);

    public static bool IsNameWithinLimit(string? name) => FieldRules.IsWithinMaxLength(name?.Trim(), NameMaxLength);

    public static bool IsDescriptionWithinLimit(string? description)
        => FieldRules.IsWithinMaxLength(description?.Trim(), DescriptionMaxLength);

    public static bool IsMerchantIdProvided(string? value) => FieldRules.IsRequired(value);

    public static bool IsMerchantIdWithinLimit(string? value)
        => FieldRules.IsWithinMaxLength(value?.Trim(), MerchantIdMaxLength);

    public static bool IsMerchantUserProvided(string? value) => FieldRules.IsRequired(value);

    public static bool IsMerchantUserWithinLimit(string? value)
        => FieldRules.IsWithinMaxLength(value?.Trim(), MerchantUserMaxLength);

    public static bool IsMerchantPasswordProvided(string? value) => FieldRules.IsRequired(value);

    public static bool IsMerchantPasswordWithinLimit(string? value)
        => FieldRules.IsWithinMaxLength(value?.Trim(), MerchantPasswordMaxLength);
}
