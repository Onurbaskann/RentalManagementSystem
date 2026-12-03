using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class InviteAcceptViewModelValidator : IValidator<InviteAcceptViewModel>
{
    public ValidationResult Validate(InviteAcceptViewModel input)
    {
        var errors = new List<ValidationError>();

        if (string.IsNullOrWhiteSpace(input.FullName))
            errors.Add(new ValidationError("Ad soyad zorunludur.", nameof(input.FullName)));
        else if (!InvitationInputRules.IsFullNameWithinLimit(input.FullName))
            errors.Add(new ValidationError($"Ad soyad en fazla {InvitationInputRules.FullNameMaxLength} karakter olabilir.", nameof(input.FullName)));

        if (string.IsNullOrWhiteSpace(input.Password))
            errors.Add(new ValidationError("Şifre zorunludur.", nameof(input.Password)));
        else
            PasswordPolicyValidation.AddViolations(errors, input.Password, nameof(input.Password));

        if (input.PasswordConfirm != input.Password)
            errors.Add(new ValidationError("Şifreler eşleşmiyor.", nameof(input.PasswordConfirm)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
