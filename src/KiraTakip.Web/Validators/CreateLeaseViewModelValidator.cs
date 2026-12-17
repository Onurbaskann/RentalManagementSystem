using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Constants;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class CreateLeaseViewModelValidator : IValidator<CreateLeaseViewModel>
{
    public ValidationResult Validate(CreateLeaseViewModel input)
    {
        var errors = new List<ValidationError>();

        LeaseSpaceSelectionValidation.AddErrors(input.SpaceIds, errors);

        if (input.TenantId <= 0)
            errors.Add(new ValidationError("Lütfen bir kiracı seçin.", nameof(input.TenantId)));

        if (input.EndDate <= input.StartDate)
            errors.Add(new ValidationError("Bitiş tarihi başlangıç tarihinden büyük olmalıdır.", nameof(input.EndDate)));

        LeaseInputValidationRules.AddDueDateRuleTypeErrors(
            input.DueDateRuleType, nameof(input.DueDateRuleType), errors);
        LeaseInputValidationRules.AddDueDayErrors(input.DueDay, nameof(input.DueDay), errors);
        LeaseInputValidationRules.AddBillingTermsErrors(
            input.BillingPeriod, input.DueDateRuleType, input.DueDay, input.IsTufeIncreaseEnabled,
            input.StartDate, input.EndDate, nameof(input.BillingPeriod), errors);
        LeaseInputValidationRules.AddPerformanceBondErrors(
            input.PerformanceBondAmount, nameof(input.PerformanceBondAmount), errors);

        LeaseLineItemValidationRules.AddErrors(
            input.LeaseLineItems
                .Where(lineItem => !input.IsRentFree
                    || !string.Equals(lineItem.ChargeTypeCode, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase))
                .ToList(),
            nameof(input.LeaseLineItems),
            errors);

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
