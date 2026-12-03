using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Tenants;

public static class TenantInputRules
{
    public const int TenantNoMaxLength = 20;
    public const int NameMaxLength = 200;
    public const int TaxNoLength = 10;
    public const int PhoneMaxLength = 30;
    public const int EmailMaxLength = 200;

    public static bool IsTenantNoWithinLimit(string? tenantNo)
        => FieldRules.IsWithinMaxLength(tenantNo, TenantNoMaxLength);

    public static bool IsNameWithinLimit(string? name)
        => FieldRules.IsWithinMaxLength(name, NameMaxLength);

    public static bool IsTaxNoFormat(string? taxNo)
        => taxNo is { Length: TaxNoLength } && taxNo.All(c => c is >= '0' and <= '9');

    public static bool IsPhoneWithinLimit(string? phone)
        => FieldRules.IsWithinMaxLength(phone, PhoneMaxLength);

    public static bool IsEmailWithinLimit(string? email)
        => FieldRules.IsWithinMaxLength(email, EmailMaxLength);

    public static bool IsEmailFormat(string? email)
        => FieldRules.IsEmail(email);
}
