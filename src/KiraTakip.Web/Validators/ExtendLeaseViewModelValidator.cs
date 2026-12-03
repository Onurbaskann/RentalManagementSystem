using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class ExtendLeaseViewModelValidator : IValidator<ExtendLeaseViewModel>
{
    public ValidationResult Validate(ExtendLeaseViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.NewEndDate == default)
            errors.Add(new ValidationError("Yeni bitiş tarihi zorunludur.", nameof(input.NewEndDate)));

        LeaseInputValidationRules.AddInflationRateErrors(
            input.ApplyInflation, input.InflationRate, nameof(input.InflationRate), errors);
        LeaseInputValidationRules.AddVatRateErrors(input.ApplyVat, input.VatRate, nameof(input.VatRate), errors);
        LeaseInputValidationRules.AddActivityDescriptionErrors(input.Description, nameof(input.Description), errors);

        LeaseRateDecisionValidation.AddErrors(input.RateDecisions, errors);

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
