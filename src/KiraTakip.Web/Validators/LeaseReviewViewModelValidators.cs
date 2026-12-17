using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Constants;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public sealed class LeaseDraftViewModelValidator : IValidator<LeaseDraftViewModel>
{
    public ValidationResult Validate(LeaseDraftViewModel input)
    {
        var errors = LeaseReviewValidation.ValidateIdentity(input.LeaseId, input.RowVersion);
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

public sealed class RequestLeaseRevisionViewModelValidator : IValidator<RequestLeaseRevisionViewModel>
{
    public ValidationResult Validate(RequestLeaseRevisionViewModel input)
        => LeaseReviewValidation.ValidateRequiredReason(input.LeaseId, input.RowVersion, input.Reason, nameof(input.Reason), "Revizyon açıklaması");
}

public sealed class DeleteLeaseDraftViewModelValidator : IValidator<DeleteLeaseDraftViewModel>
{
    public ValidationResult Validate(DeleteLeaseDraftViewModel input)
        => LeaseReviewValidation.ValidateRequiredReason(input.LeaseId, input.RowVersion, input.Reason, nameof(input.Reason), "Silme açıklaması");
}

public sealed class ApproveLeaseViewModelValidator : IValidator<ApproveLeaseViewModel>
{
    public ValidationResult Validate(ApproveLeaseViewModel input)
    {
        var errors = LeaseReviewValidation.ValidateIdentity(input.LeaseId, input.RowVersion);
        if (input.Explanation?.Trim().Length > KiraTakip.Domain.Leases.LeaseInputRules.ExplanationMaxLength)
            errors.Add(new ValidationError($"Onay açıklaması en fazla {KiraTakip.Domain.Leases.LeaseInputRules.ExplanationMaxLength} karakter olabilir.", nameof(input.Explanation)));
        LeaseRateDecisionValidation.AddErrors(input.RateDecisions, errors);
        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

internal static class LeaseSpaceSelectionValidation
{
    public const string Field = "SpaceIds";

    public static void AddErrors(IReadOnlyCollection<int>? spaceIds, List<ValidationError> errors)
    {
        if (spaceIds is null || spaceIds.Count == 0 || spaceIds.Any(id => id <= 0))
            errors.Add(new ValidationError("Lütfen en az bir alan seçin.", Field));
        else if (spaceIds.Distinct().Count() != spaceIds.Count)
            errors.Add(new ValidationError("Aynı alan birden fazla kez seçilemez.", Field));
    }
}

internal static class LeaseReviewValidation
{
    public static ValidationResult ValidateRequiredReason(
        int leaseId,
        byte[] rowVersion,
        string? reason,
        string field,
        string label)
    {
        var errors = ValidateIdentity(leaseId, rowVersion);
        var normalized = reason?.Trim();
        if (string.IsNullOrEmpty(normalized))
            errors.Add(new ValidationError($"{label} zorunludur.", field));
        else if (normalized.Length > 1000)
            errors.Add(new ValidationError($"{label} en fazla 1000 karakter olabilir.", field));
        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }

    public static List<ValidationError> ValidateIdentity(int leaseId, byte[]? rowVersion)
    {
        var errors = new List<ValidationError>();
        if (leaseId <= 0)
            errors.Add(new ValidationError("Sözleşme başvurusu bulunamadı.", "LeaseId"));
        if (rowVersion is not { Length: > 0 })
            errors.Add(new ValidationError("Başvuru sürüm bilgisi eksik. Sayfayı yenileyip tekrar deneyin.", "RowVersion"));
        return errors;
    }
}
