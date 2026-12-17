using KiraTakip.Domain.Common;
using KiraTakip.Domain.Identity;
using KiraTakip.Domain.Tenants;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class TenantFormViewModelValidator : IValidator<TenantFormViewModel>
{
    public ValidationResult Validate(TenantFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (!TenantInputRules.IsTenantNoWithinLimit(input.TenantNo))
            errors.Add(new ValidationError($"Kiracı No en fazla {TenantInputRules.TenantNoMaxLength} karakter olabilir.", nameof(input.TenantNo)));

        if (!input.TenantCategoryId.HasValue || input.TenantCategoryId <= 0)
            errors.Add(new ValidationError("Kiracı kategorisi seçilmelidir.", nameof(input.TenantCategoryId)));

        if (!input.SectorId.HasValue || input.SectorId <= 0)
            errors.Add(new ValidationError("Sektör seçilmelidir.", nameof(input.SectorId)));

        if (!TenantInputRules.IsValidType(input.Type))
            errors.Add(new ValidationError("Geçerli bir kiracı türü seçilmelidir.", nameof(input.Type)));

        var nameLabel =TenantInputRules.NameLabel(input.Type);
        if (!FieldRules.IsRequired(input.Name))
            errors.Add(new ValidationError($"{nameLabel} zorunludur.", nameof(input.Name)));
        else if (!TenantInputRules.IsNameWithinLimit(input.Name))
            errors.Add(new ValidationError($"{nameLabel} en fazla {TenantInputRules.NameMaxLength} karakter olabilir.", nameof(input.Name)));

        if (!FieldRules.IsRequired(input.TaxNo))
            errors.Add(new ValidationError($"{TenantInputRules.IdentityNoLabel(input.Type)} zorunludur.", nameof(input.TaxNo)));
        else if (!TenantInputRules.IsIdentityNo(input.Type, input.TaxNo))
            errors.Add(new ValidationError(TenantInputRules.IdentityNoInvalidMessage(input.Type), nameof(input.TaxNo)));

        if (TenantInputRules.IsTaxOfficeRequired(input.Type) && !FieldRules.IsRequired(input.TaxOffice))
            errors.Add(new ValidationError("Vergi Dairesi zorunludur.", nameof(input.TaxOffice)));

        if (!FieldRules.IsRequired(input.Phone))
            errors.Add(new ValidationError("Telefon zorunludur.", nameof(input.Phone)));
        else if (!TenantInputRules.IsPhoneWithinLimit(input.Phone))
            errors.Add(new ValidationError($"Telefon en fazla {TenantInputRules.PhoneMaxLength} karakter olabilir.", nameof(input.Phone)));

        if (!FieldRules.IsRequired(input.Email))
            errors.Add(new ValidationError("E-posta zorunludur.", nameof(input.Email)));
        else if (!TenantInputRules.IsEmailWithinLimit(input.Email))
            errors.Add(new ValidationError($"E-posta en fazla {TenantInputRules.EmailMaxLength} karakter olabilir.", nameof(input.Email)));
        else if (!TenantInputRules.IsEmailFormat(input.Email))
            errors.Add(new ValidationError("Geçerli bir e-posta adresi giriniz.", nameof(input.Email)));

        if (!FieldRules.IsRequired(input.Address))
            errors.Add(new ValidationError("Adres zorunludur.", nameof(input.Address)));

        if (!string.IsNullOrWhiteSpace(input.InitialRepresentativeEmail))
        {
            if (!InvitationInputRules.IsEmailWithinLimit(input.InitialRepresentativeEmail))
                errors.Add(new ValidationError($"İlk kiracı yetkilisi e-postası en fazla {InvitationInputRules.EmailMaxLength} karakter olabilir.", nameof(input.InitialRepresentativeEmail)));
            else if (!InvitationInputRules.IsEmailFormat(input.InitialRepresentativeEmail))
                errors.Add(new ValidationError("Geçerli bir e-posta adresi giriniz.", nameof(input.InitialRepresentativeEmail)));
        }

        if (!InvitationInputRules.IsFullNameWithinLimit(input.InitialRepresentativeFullName))
            errors.Add(new ValidationError($"İlk kiracı yetkilisi adı en fazla {InvitationInputRules.FullNameMaxLength} karakter olabilir.", nameof(input.InitialRepresentativeFullName)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
