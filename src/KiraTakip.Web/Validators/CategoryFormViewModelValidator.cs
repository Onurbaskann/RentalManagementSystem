using KiraTakip.Domain.Tenants;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class CategoryFormViewModelValidator : IValidator<CategoryFormViewModel>
{
    public ValidationResult Validate(CategoryFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (!TenantCategoryInputRules.IsNameProvided(input.Name))
            errors.Add(new ValidationError("Ad zorunludur.", nameof(input.Name)));
        else if (!TenantCategoryInputRules.IsNameWithinLimit(input.Name))
            errors.Add(new ValidationError($"Ad en fazla {TenantCategoryInputRules.NameMaxLength} karakter olabilir.", nameof(input.Name)));

        if (!TenantCategoryInputRules.IsValidOrder(input.Order))
            errors.Add(new ValidationError($"Sıra en az {TenantCategoryInputRules.OrderMin} olmalıdır.", nameof(input.Order)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
