using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class RateMatrixPostViewModelValidator : IValidator<RateMatrixPostViewModel>
{
    public ValidationResult Validate(RateMatrixPostViewModel input)
    {
        var errors = new List<ValidationError>();

        for (var i = 0; i < input.Cells.Count; i++)
        {
            var cell = input.Cells[i];

            if (cell.CalculationMethod is not (CalculationMethod.Fixed or CalculationMethod.M2))
                errors.Add(new ValidationError(
                    "Geçerli bir hesaplama yöntemi seçilmelidir.",
                    $"{nameof(input.Cells)}[{i}].{nameof(cell.CalculationMethod)}"));
            if (!KiraTakip.Domain.Pricing.RateValueInputRules.IsValidUnitValue(cell.UnitValue))
                errors.Add(new ValidationError(
                    KiraTakip.Domain.Pricing.RateValueInputRules.InvalidUnitValueMessage,
                    $"{nameof(input.Cells)}[{i}].{nameof(cell.UnitValue)}"));
            if (cell.KdvRate is null)
                errors.Add(new ValidationError(
                    "KDV oranı zorunludur.",
                    $"{nameof(input.Cells)}[{i}].{nameof(cell.KdvRate)}"));
            else if (cell.KdvRate is < 0 or > 100)
                errors.Add(new ValidationError(
                    KiraTakip.Domain.Financial.VatPolicy.InvalidRateMessage,
                    $"{nameof(input.Cells)}[{i}].{nameof(cell.KdvRate)}"));
        }

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
