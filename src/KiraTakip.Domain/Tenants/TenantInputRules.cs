using KiraTakip.Domain.Common;
using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Tenants;

public static class TenantInputRules
{
    public const int TenantNoMaxLength = 20;
    public const int NameMaxLength = 200;
    public const int TaxNoLength = 10;
    public const int TcknLength = 11;
    public const int PhoneMaxLength = 30;
    public const int EmailMaxLength = 200;

    public static bool IsTenantNoWithinLimit(string? tenantNo)
        => FieldRules.IsWithinMaxLength(tenantNo, TenantNoMaxLength);

    public static bool IsNameWithinLimit(string? name)
        => FieldRules.IsWithinMaxLength(name, NameMaxLength);

    public static bool IsTaxNoFormat(string? taxNo)
        => taxNo is { Length: TaxNoLength } && IsAllAsciiDigits(taxNo);

    public static bool IsTckn(string? value)
    {
        if (value is not { Length: TcknLength } || !IsAllAsciiDigits(value) || value[0] == '0')
            return false;

        var d = value.Select(c => c - '0').ToArray();
        var odd = d[0] + d[2] + d[4] + d[6] + d[8];
        var even = d[1] + d[3] + d[5] + d[7];
        var tenth = (((odd * 7 - even) % 10) + 10) % 10;
        if (d[9] != tenth)
            return false;

        return d[10] == (d.Take(10).Sum() % 10);
    }

    public static bool IsValidType(TenantType type) => Enum.IsDefined(type);

    public static bool IsIdentityNo(TenantType type, string? value)
        => type == TenantType.Gercek ? IsTckn(value) : IsTaxNoFormat(value);

    public static bool IsTaxOfficeRequired(TenantType type) => type != TenantType.Gercek;

    public static bool AllowsCommercialRegistration(TenantType type) => type != TenantType.Gercek;

    public static string NameLabel(TenantType type)
        => type == TenantType.Gercek ? "Ad Soyad" : "Firma / Kurum Adı";

    public static string IdentityNoLabel(TenantType type)
        => type == TenantType.Gercek ? "T.C. Kimlik No" : "Vergi No";

    public static string TypeLabel(TenantType type)
        => type == TenantType.Gercek ? "Gerçek" : "Tüzel";

    public static string ProfileTitle(TenantType type)
        => type == TenantType.Gercek ? "Kişisel Bilgiler" : "Firma Profili";

    public static string InfoCardTitle(TenantType type)
        => type == TenantType.Gercek ? "Kişi Bilgisi" : "Kurum Bilgisi";

    public static string IdentityNoInvalidMessage(TenantType type)
        => type == TenantType.Gercek
            ? $"T.C. Kimlik No {TcknLength} haneli ve geçerli bir kimlik numarası olmalıdır."
            : $"Vergi No {TaxNoLength} haneli rakamdan oluşmalıdır.";

    private static bool IsAllAsciiDigits(string value)
        => value.All(c => c is >= '0' and <= '9');

    public static bool IsPhoneWithinLimit(string? phone)
        => FieldRules.IsWithinMaxLength(phone, PhoneMaxLength);

    public static bool IsEmailWithinLimit(string? email)
        => FieldRules.IsWithinMaxLength(email, EmailMaxLength);

    public static bool IsEmailFormat(string? email)
        => FieldRules.IsEmail(email);
}
