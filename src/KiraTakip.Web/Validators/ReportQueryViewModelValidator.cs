using KiraTakip.Domain.Reporting;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class ReportQueryViewModelValidator : IValidator<ReportQueryViewModel>
{
    public ValidationResult Validate(ReportQueryViewModel input)
    {
        if (input.Year == null || ReportInputRules.IsValidYear(input.Year.Value))
            return ValidationResult.Valid();

        return ValidationResult.Invalid(new ValidationError(
            $"Yıl {ReportInputRules.YearMin} ile {ReportInputRules.YearMax} arasında olmalıdır.",
            nameof(input.Year)));
    }
}
