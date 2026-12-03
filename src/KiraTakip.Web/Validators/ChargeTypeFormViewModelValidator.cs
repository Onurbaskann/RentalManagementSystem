using KiraTakip.Domain.Charges;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class ChargeTypeFormViewModelValidator : IValidator<ChargeTypeFormViewModel>
{
    public ValidationResult Validate(ChargeTypeFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (!ChargeTypeInputRules.IsNameProvided(input.Name))
            errors.Add(new ValidationError("Ad zorunludur.", nameof(input.Name)));
        else if (!ChargeTypeInputRules.IsNameWithinLimit(input.Name))
            errors.Add(new ValidationError($"Ad en fazla {ChargeTypeInputRules.NameMaxLength} karakter olabilir.", nameof(input.Name)));

        if (!ChargeTypeInputRules.IsValidSortOrder(input.SortOrder))
            errors.Add(new ValidationError($"Sıra en az {ChargeTypeInputRules.SortOrderMin} olmalıdır.", nameof(input.SortOrder)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
