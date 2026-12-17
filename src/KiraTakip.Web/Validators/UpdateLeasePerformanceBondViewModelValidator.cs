using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class UpdateLeasePerformanceBondViewModelValidator : IValidator<UpdateLeasePerformanceBondViewModel>
{
    public ValidationResult Validate(UpdateLeasePerformanceBondViewModel input)
    {
        var errors = new List<ValidationError>();

        LeaseInputValidationRules.AddPerformanceBondErrors(
            input.PerformanceBondAmount, nameof(input.PerformanceBondAmount), errors);

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
