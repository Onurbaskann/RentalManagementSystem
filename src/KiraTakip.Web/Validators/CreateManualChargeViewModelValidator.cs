using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Common;
using KiraTakip.Domain.Financial;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class CreateManualChargeViewModelValidator : IValidator<CreateManualChargeViewModel>
{
    public ValidationResult Validate(CreateManualChargeViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.TenantId <= 0)
            errors.Add(new ValidationError("Kiracı seçilmelidir.", nameof(input.TenantId)));

        if (input.SpaceId <= 0)
            errors.Add(new ValidationError("Alan seçilmelidir.", nameof(input.SpaceId)));

        if (input.ChargeTypeId <= 0)
            errors.Add(new ValidationError("Borç tipi seçilmelidir.", nameof(input.ChargeTypeId)));

        if (!FieldRules.IsRequired(input.Description))
            errors.Add(new ValidationError("Açıklama zorunludur.", nameof(input.Description)));
        else if (!ManualChargeInputRules.IsValidDescription(input.Description))
            errors.Add(new ValidationError($"Açıklama en fazla {ManualChargeInputRules.DescriptionMaxLength} karakter olabilir.", nameof(input.Description)));

        if (!ManualChargeInputRules.IsAmountAtLeastMin(input.Amount))
            errors.Add(new ValidationError($"Tutar en az {ManualChargeInputRules.AmountMin.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} olmalıdır.", nameof(input.Amount)));
        else if (!ManualChargeInputRules.HasValidAmountDecimals(input.Amount))
            errors.Add(new ValidationError($"Tutar en fazla {ManualChargeInputRules.AmountDecimals} ondalık basamak içerebilir.", nameof(input.Amount)));
        else if (!ManualChargeInputRules.IsAmountAtMostMax(input.Amount))
            errors.Add(new ValidationError($"Tutar en fazla {ManualChargeInputRules.AmountMax:N2} olabilir.", nameof(input.Amount)));

        if (!ManualChargeInputRules.IsDueDateProvided(input.DueDate))
            errors.Add(new ValidationError("Vade tarihi zorunludur.", nameof(input.DueDate)));
        else if (!ManualChargeInputRules.IsDueDateWithinRange(input.DueDate))
            errors.Add(new ValidationError("Vade tarihi geçerli aralığın dışındadır.", nameof(input.DueDate)));

        if (!ManualChargeInputRules.IsValidVatRate(input.VatRate))
            errors.Add(new ValidationError(VatPolicy.InvalidRateMessage, nameof(input.VatRate)));

        if (!ManualChargeInputRules.IsValidNote(input.Note))
            errors.Add(new ValidationError($"Not en fazla {ManualChargeInputRules.NoteMaxLength} karakter olabilir.", nameof(input.Note)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
