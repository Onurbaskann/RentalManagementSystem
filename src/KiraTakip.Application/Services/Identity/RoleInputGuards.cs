using KiraTakip.Domain.Common;
using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Exceptions;

namespace KiraTakip.Services.Identity;

internal static class RoleInputGuards
{
    public static void Ensure(string? name, string? description)
    {
        Guard.InvalidField(
            !FieldRules.IsRequired(name),
            "Name",
            "Rol adı zorunludur.",
            "Role.NameRequired");
        Guard.InvalidField(
            !RoleInputRules.IsNameWithinLimit(name),
            "Name",
            $"Rol adı en fazla {RoleInputRules.NameMaxLength} karakter olabilir.",
            "Role.NameTooLong");
        Guard.InvalidField(
            !RoleInputRules.IsDescriptionWithinLimit(description),
            "Description",
            $"Açıklama en fazla {RoleInputRules.DescriptionMaxLength} karakter olabilir.",
            "Role.DescriptionTooLong");
    }
}
