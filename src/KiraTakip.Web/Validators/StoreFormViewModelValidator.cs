using KiraTakip.Domain.Payments;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class StoreFormViewModelValidator : IValidator<StoreFormViewModel>
{
    public ValidationResult Validate(StoreFormViewModel input)
    {
        var errors = new List<ValidationError>();
        if (!StoreInputRules.IsNameProvided(input.Name))
            errors.Add(new ValidationError("Ad zorunludur.", nameof(input.Name)));
        else if (!StoreInputRules.IsNameWithinLimit(input.Name))
            errors.Add(new ValidationError($"Ad en fazla {StoreInputRules.NameMaxLength} karakter olabilir.", nameof(input.Name)));

        if (!StoreInputRules.IsDescriptionWithinLimit(input.Description))
            errors.Add(new ValidationError($"Açıklama en fazla {StoreInputRules.DescriptionMaxLength} karakter olabilir.", nameof(input.Description)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
