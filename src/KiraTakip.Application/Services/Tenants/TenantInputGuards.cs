using KiraTakip.Domain.Common;
using KiraTakip.Domain.Tenants;
using KiraTakip.Infrastructure.Exceptions;

namespace KiraTakip.Services.Tenants;

internal static class TenantInputGuards
{
    public static void EnsureTenantNo(string? tenantNo, string field = "TenantNo")
        => Guard.InvalidField(
            !TenantInputRules.IsTenantNoWithinLimit(tenantNo),
            field,
            $"Kiracı No en fazla {TenantInputRules.TenantNoMaxLength} karakter olabilir.",
            "Tenant.TenantNoTooLong");

    public static void EnsureFields(
        string? name,
        string? taxNo,
        string? taxOffice,
        string? phone,
        string? email,
        string? address)
    {
        Guard.InvalidField(
            !FieldRules.IsRequired(name),
            "Name",
            "Firma / Kurum Adı zorunludur.",
            "Tenant.NameRequired");
        Guard.InvalidField(
            !TenantInputRules.IsNameWithinLimit(name),
            "Name",
            $"Firma / Kurum Adı en fazla {TenantInputRules.NameMaxLength} karakter olabilir.",
            "Tenant.NameTooLong");

        Guard.InvalidField(
            !FieldRules.IsRequired(taxNo),
            "TaxNo",
            "Vergi No zorunludur.",
            "Tenant.TaxNoRequired");
        Guard.InvalidField(
            !TenantInputRules.IsTaxNoFormat(taxNo),
            "TaxNo",
            $"Vergi No {TenantInputRules.TaxNoLength} haneli rakamdan oluşmalıdır.",
            "Tenant.TaxNoInvalid");

        Guard.InvalidField(
            !FieldRules.IsRequired(taxOffice),
            "TaxOffice",
            "Vergi Dairesi zorunludur.",
            "Tenant.TaxOfficeRequired");

        Guard.InvalidField(
            !FieldRules.IsRequired(phone),
            "Phone",
            "Telefon zorunludur.",
            "Tenant.PhoneRequired");
        Guard.InvalidField(
            !TenantInputRules.IsPhoneWithinLimit(phone),
            "Phone",
            $"Telefon en fazla {TenantInputRules.PhoneMaxLength} karakter olabilir.",
            "Tenant.PhoneTooLong");

        Guard.InvalidField(
            !FieldRules.IsRequired(email),
            "Email",
            "E-posta zorunludur.",
            "Tenant.EmailRequired");
        Guard.InvalidField(
            !TenantInputRules.IsEmailWithinLimit(email),
            "Email",
            $"E-posta en fazla {TenantInputRules.EmailMaxLength} karakter olabilir.",
            "Tenant.EmailTooLong");
        Guard.InvalidField(
            !TenantInputRules.IsEmailFormat(email),
            "Email",
            "Geçerli bir e-posta adresi giriniz.",
            "Tenant.EmailInvalid");

        Guard.InvalidField(
            !FieldRules.IsRequired(address),
            "Address",
            "Adres zorunludur.",
            "Tenant.AddressRequired");
    }
}
