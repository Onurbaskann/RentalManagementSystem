using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class TenantInvitationFormViewModelValidator : IValidator<TenantInvitationFormViewModel>
{
    public ValidationResult Validate(TenantInvitationFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (string.IsNullOrWhiteSpace(input.Email))
            errors.Add(new ValidationError("E-posta zorunludur.", nameof(input.Email)));
        else if (!InvitationInputRules.IsEmailWithinLimit(input.Email))
            errors.Add(new ValidationError($"E-posta en fazla {InvitationInputRules.EmailMaxLength} karakter olabilir.", nameof(input.Email)));
        else if (!InvitationInputRules.IsEmailFormat(input.Email))
            errors.Add(new ValidationError("Geçerli bir e-posta adresi giriniz.", nameof(input.Email)));

        if (!InvitationInputRules.IsFullNameWithinLimit(input.FullName))
            errors.Add(new ValidationError($"Ad soyad en fazla {InvitationInputRules.FullNameMaxLength} karakter olabilir.", nameof(input.FullName)));

        if (input.RoleId < 1)
            errors.Add(new ValidationError("Rol seçilmelidir.", nameof(input.RoleId)));

        if (input.SpaceIds.Any(spaceId => spaceId < 1)
            || input.SpaceIds.Count != input.SpaceIds.Distinct().Count())
            errors.Add(new ValidationError("Alan seçimi geçersizdir.", nameof(input.SpaceIds)));

        return errors.Count == 0
            ? ValidationResult.Valid()
            : ValidationResult.Invalid(errors);
    }
}