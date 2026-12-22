using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class UpdateLeaseDueDateViewModelValidator : IValidator<UpdateLeaseDueDateViewModel>
{
    public ValidationResult Validate(UpdateLeaseDueDateViewModel input)
    {
        var errors = new List<ValidationError>();

        LeaseInputValidationRules.AddPaymentGraceDaysErrors(input.PaymentGraceDays, nameof(input.PaymentGraceDays), errors);
        LeaseInputValidationRules.AddActivityDescriptionErrors(input.Description, nameof(input.Description), errors);

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
