using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class RoleCreateViewModelValidator : IValidator<RoleCreateViewModel>
{
    public ValidationResult Validate(RoleCreateViewModel input)
    {
        var errors = new List<ValidationError>();

        if (string.IsNullOrWhiteSpace(input.Name))
            errors.Add(new ValidationError("Rol adı zorunludur.", nameof(input.Name)));
        else if (!RoleInputRules.IsNameWithinLimit(input.Name))
            errors.Add(new ValidationError($"Rol adı en fazla {RoleInputRules.NameMaxLength} karakter olabilir.", nameof(input.Name)));

        if (!RoleInputRules.IsDescriptionWithinLimit(input.Description))
            errors.Add(new ValidationError($"Açıklama en fazla {RoleInputRules.DescriptionMaxLength} karakter olabilir.", nameof(input.Description)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
