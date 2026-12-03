using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Identity;

public static class InvitationInputRules
{
    public const int EmailMaxLength = 256;
    public const int FullNameMaxLength = 200;

    public static bool IsEmailWithinLimit(string? email)
        => FieldRules.IsWithinMaxLength(email, EmailMaxLength);

    public static bool IsEmailFormat(string? email)
        => FieldRules.IsEmail(email);

    public static bool IsFullNameWithinLimit(string? fullName)
        => FieldRules.IsWithinMaxLength(fullName, FullNameMaxLength);
}
