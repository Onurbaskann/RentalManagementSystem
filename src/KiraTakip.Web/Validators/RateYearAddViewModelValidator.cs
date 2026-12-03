using KiraTakip.Domain.Pricing;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class RateYearAddViewModelValidator : IValidator<RateYearAddViewModel>
{
    public ValidationResult Validate(RateYearAddViewModel input)
    {
        if (!RateScheduleInputRules.IsValidYear(input.Year))
            return ValidationResult.Invalid(new ValidationError(
                $"Yıl {RateScheduleInputRules.YearMin}-{RateScheduleInputRules.YearMax} arasında olmalıdır.",
                nameof(input.Year)));

        return ValidationResult.Valid();
    }
}
