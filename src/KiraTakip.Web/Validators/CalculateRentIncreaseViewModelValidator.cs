using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class CalculateRentIncreaseViewModelValidator : IValidator<CalculateRentIncreaseViewModel>
{
    public ValidationResult Validate(CalculateRentIncreaseViewModel input)
    {
        var errors = new List<ValidationError>();

        if (!LeaseInputRules.IsRentAmountNotNegative(input.CurrentAmount))
            errors.Add(new ValidationError("Mevcut tutar negatif olamaz.", nameof(input.CurrentAmount)));
        else if (!LeaseInputRules.IsRentAmountAtMostMax(input.CurrentAmount))
            errors.Add(new ValidationError("Mevcut tutar çok büyük.", nameof(input.CurrentAmount)));
        LeaseInputValidationRules.AddInflationRateErrors(
            true, input.InflationRate, nameof(input.InflationRate), errors);
        LeaseInputValidationRules.AddVatRateErrors(input.ApplyVat, input.VatRate, nameof(input.VatRate), errors);

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
