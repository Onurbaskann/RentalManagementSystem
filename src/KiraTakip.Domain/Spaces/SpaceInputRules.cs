using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Spaces;

public static class SpaceInputRules
{
    public const int CodeMaxLength = 50;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 1000;

    public static bool IsValidDescription(string? value) => FieldRules.IsWithinMaxLength(value, DescriptionMaxLength);
}
