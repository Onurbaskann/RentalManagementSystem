using KiraTakip.Domain.Charges;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class CancelManualChargeViewModelValidator : IValidator<CancelManualChargeViewModel>
{
    public ValidationResult Validate(CancelManualChargeViewModel input)
    {
        var errors = new List<ValidationError>();

        if (!ManualChargeInputRules.IsReasonProvided(input.Reason))
            errors.Add(new ValidationError("İptal nedeni zorunludur.", nameof(input.Reason)));
        else if (input.Reason.Length > ManualChargeInputRules.CancellationNoteMaxLength)
            errors.Add(new ValidationError($"İptal nedeni en fazla {ManualChargeInputRules.CancellationNoteMaxLength} karakter olabilir.", nameof(input.Reason)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
