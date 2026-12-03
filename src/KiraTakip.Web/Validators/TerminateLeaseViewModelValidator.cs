using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class TerminateLeaseViewModelValidator : IValidator<TerminateLeaseViewModel>
{
    public ValidationResult Validate(TerminateLeaseViewModel input)
    {
        var errors = new List<ValidationError>();

        LeaseInputValidationRules.AddTerminationReasonErrors(
            input.TerminationReason, nameof(input.TerminationReason), errors);
        LeaseInputValidationRules.AddActivityDescriptionErrors(input.Description, nameof(input.Description), errors);

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
