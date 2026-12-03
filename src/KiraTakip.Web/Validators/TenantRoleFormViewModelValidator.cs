using KiraTakip.Authorization;
using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class TenantRoleFormViewModelValidator : IValidator<TenantRoleFormViewModel>
{
    public ValidationResult Validate(TenantRoleFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (string.IsNullOrWhiteSpace(input.Name))
            errors.Add(new ValidationError("Rol adı zorunludur.", nameof(input.Name)));
        else if (!RoleInputRules.IsNameWithinLimit(input.Name))
            errors.Add(new ValidationError($"Rol adı en fazla {RoleInputRules.NameMaxLength} karakter olabilir.", nameof(input.Name)));

        if (!RoleInputRules.IsDescriptionWithinLimit(input.Description))
            errors.Add(new ValidationError($"Açıklama en fazla {RoleInputRules.DescriptionMaxLength} karakter olabilir.", nameof(input.Description)));

        if (input.SelectedPermissions.Any(permission => !PermissionCatalog.TenantAll.Contains(permission)))
            errors.Add(new ValidationError("Geçersiz izin seçimi.", nameof(input.SelectedPermissions)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
