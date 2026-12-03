using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Identity;

public static class RoleInputRules
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    public static bool IsNameWithinLimit(string? name)
        => FieldRules.IsWithinMaxLength(name, NameMaxLength);

    public static bool IsDescriptionWithinLimit(string? description)
        => FieldRules.IsWithinMaxLength(description, DescriptionMaxLength);
}
