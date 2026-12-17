using KiraTakip.Domain.Common;
using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Documents;

public static class DocumentTypeInputRules
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 500;
    public const int AllowedExtensionsMaxLength = 200;
    public const int CodeMaxLength = 50;
    public const int MaxSizeMbMin = 1;
    public const int MaxSizeMbMax = 100;
    public const int SortOrderMin = 1;
    public const int SortOrderMax = 9999;

    public static bool IsNameProvided(string? name) => FieldRules.IsRequired(name);

    public static bool IsNameWithinLimit(string? name) => FieldRules.IsWithinMaxLength(name, NameMaxLength);

    public static bool IsDescriptionWithinLimit(string? description)
        => FieldRules.IsWithinMaxLength(description, DescriptionMaxLength);

    public static bool AreAllowedExtensionsProvided(string? extensions) => FieldRules.IsRequired(extensions);

    public static bool AreAllowedExtensionsWithinLimit(string? extensions)
        => FieldRules.IsWithinMaxLength(extensions, AllowedExtensionsMaxLength);

    public static bool IsMaxSizeMbInRange(int maxSizeMb)
        => FieldRules.IsInRange(maxSizeMb, MaxSizeMbMin, MaxSizeMbMax);

    public static bool IsApplicableTenantTypeValid(DocumentOwnerType targetEntity, DocumentTenantScope scope)
        => Enum.IsDefined(scope)
            && (targetEntity == DocumentOwnerType.Tenant || scope == DocumentTenantScope.Hepsi);

    public static bool IsSortOrderInRange(int sortOrder)
        => FieldRules.IsInRange(sortOrder, SortOrderMin, SortOrderMax);
}
