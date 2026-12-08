using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public sealed class LeaseGroupFormViewModelValidator : IValidator<LeaseGroupFormViewModel>
{
    public ValidationResult Validate(LeaseGroupFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.IsEdit)
            LeaseGroupValidation.AddRowVersionError(input.RowVersion, errors);
        if (input.IsEdit is false && input.SpaceId is null or <= 0)
            errors.Add(new ValidationError("Lütfen bir alan seçin.", nameof(input.SpaceId)));
        LeaseInputValidationRules.AddStartDateErrors(input.StartDate, nameof(input.StartDate), errors);
        if (LeaseInputRules.IsStartDateProvided(input.StartDate)
            && !LeaseSchedulePolicy.HasValidDateRange(input.StartDate, input.EndDate))
            errors.Add(new ValidationError("Bitiş tarihi başlangıç tarihinden büyük olmalıdır.", nameof(input.EndDate)));
        LeaseInputValidationRules.AddDueDateRuleTypeErrors(
            input.DueDateRuleType, nameof(input.DueDateRuleType), errors);
        LeaseInputValidationRules.AddDueDayErrors(input.DueDay, nameof(input.DueDay), errors);

        for (var index = 0; index < input.Members.Count; index++)
        {
            var member = input.Members[index];
            var prefix = $"{nameof(input.Members)}[{index}]";
            if (member.TenantId <= 0)
                errors.Add(new ValidationError("Lütfen bir kiracı seçin.", $"{prefix}.{nameof(member.TenantId)}"));
            if (member.Area <= 0)
                errors.Add(new ValidationError("m² sıfırdan büyük olmalıdır.", $"{prefix}.{nameof(member.Area)}"));

            LeaseLineItemValidationRules.AddErrors(
                member.LeaseLineItems
                    .Where(lineItem => !input.IsRentFree
                        || !string.Equals(lineItem.ChargeTypeCode, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase))
                    .ToList(),
                $"{prefix}.{nameof(member.LeaseLineItems)}",
                errors);
        }

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

public sealed class ApproveLeaseGroupViewModelValidator : IValidator<ApproveLeaseGroupViewModel>
{
    public ValidationResult Validate(ApproveLeaseGroupViewModel input)
    {
        var errors = LeaseGroupValidation
            .Validate(input.GroupId, input.RowVersion, input.Explanation, required: false, "Onay açıklaması")
            .Errors.ToList();
        LeaseRateDecisionValidation.AddErrors(input.RateDecisions, errors);
        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

public sealed class ResubmitLeaseGroupViewModelValidator : IValidator<ResubmitLeaseGroupViewModel>
{
    public ValidationResult Validate(ResubmitLeaseGroupViewModel input)
        => LeaseGroupValidation.Validate(input.GroupId, input.RowVersion, input.Explanation, required: false, "Açıklama");
}

public sealed class DeleteLeaseGroupDraftViewModelValidator : IValidator<DeleteLeaseGroupDraftViewModel>
{
    public ValidationResult Validate(DeleteLeaseGroupDraftViewModel input)
        => LeaseGroupValidation.Validate(input.GroupId, input.RowVersion, input.Explanation, required: true, "Silme açıklaması");
}

internal static class LeaseGroupValidation
{
    public static void AddRowVersionError(byte[]? rowVersion, List<ValidationError> errors)
    {
        if (rowVersion is not { Length: > 0 })
            errors.Add(new ValidationError("Grup sürüm bilgisi eksik. Sayfayı yenileyip tekrar deneyin.", nameof(LeaseGroupFormViewModel.RowVersion)));
    }

    public static ValidationResult Validate(int groupId, byte[]? rowVersion, string? explanation, bool required, string label)
    {
        var errors = new List<ValidationError>();
        if (groupId <= 0)
            errors.Add(new ValidationError("Sözleşme grubu bulunamadı.", "GroupId"));
        AddRowVersionError(rowVersion, errors);
        var normalized = explanation?.Trim();
        if (required && string.IsNullOrEmpty(normalized))
            errors.Add(new ValidationError($"{label} zorunludur.", "Explanation"));
        else if (normalized?.Length > KiraTakip.Domain.Leases.LeaseInputRules.ExplanationMaxLength)
            errors.Add(new ValidationError($"{label} en fazla {KiraTakip.Domain.Leases.LeaseInputRules.ExplanationMaxLength} karakter olabilir.", "Explanation"));
        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

public sealed class ExtendLeaseGroupViewModelValidator : IValidator<ExtendLeaseGroupViewModel>
{
    public ValidationResult Validate(ExtendLeaseGroupViewModel input)
    {
        var errors = new List<ValidationError>();
        if (input.GroupId <= 0)
            errors.Add(new ValidationError("Sözleşme grubu bulunamadı.", nameof(input.GroupId)));
        LeaseGroupValidation.AddRowVersionError(input.RowVersion, errors);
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

public sealed class TerminateLeaseGroupViewModelValidator : IValidator<TerminateLeaseGroupViewModel>
{
    public ValidationResult Validate(TerminateLeaseGroupViewModel input)
    {
        var errors = new List<ValidationError>();
        if (input.GroupId <= 0)
            errors.Add(new ValidationError("Sözleşme grubu bulunamadı.", nameof(input.GroupId)));
        LeaseGroupValidation.AddRowVersionError(input.RowVersion, errors);
        if (input.TerminationDate == default)
            errors.Add(new ValidationError("Fesih tarihi zorunludur.", nameof(input.TerminationDate)));
        LeaseInputValidationRules.AddTerminationReasonErrors(
            input.TerminationReason, nameof(input.TerminationReason), errors);
        LeaseInputValidationRules.AddActivityDescriptionErrors(input.Description, nameof(input.Description), errors);
        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

public sealed class LeaseGroupRestructureViewModelValidator : IValidator<LeaseGroupRestructureViewModel>
{
    public ValidationResult Validate(LeaseGroupRestructureViewModel input)
    {
        var errors = new List<ValidationError>();
        if (input.GroupId <= 0)
            errors.Add(new ValidationError("Sözleşme grubu bulunamadı.", nameof(input.GroupId)));
        LeaseGroupValidation.AddRowVersionError(input.RowVersion, errors);
        if (input.TerminationDate == default)
            errors.Add(new ValidationError("Fesih tarihi zorunludur.", nameof(input.TerminationDate)));
        LeaseInputValidationRules.AddTerminationReasonErrors(
            input.TerminationReason, nameof(input.TerminationReason), errors);
        LeaseInputValidationRules.AddActivityDescriptionErrors(
            input.TerminationDescription, nameof(input.TerminationDescription), errors, "Fesih açıklaması");
        if (input.EndDate <= input.StartDate)
            errors.Add(new ValidationError("Bitiş tarihi başlangıç tarihinden büyük olmalıdır.", nameof(input.EndDate)));
        LeaseInputValidationRules.AddDueDateRuleTypeErrors(
            input.DueDateRuleType, nameof(input.DueDateRuleType), errors);
        LeaseInputValidationRules.AddDueDayErrors(input.DueDay, nameof(input.DueDay), errors);

        for (var index = 0; index < input.Members.Count; index++)
        {
            var member = input.Members[index];
            var prefix = $"{nameof(input.Members)}[{index}]";
            if (member.TenantId <= 0)
                errors.Add(new ValidationError("Lütfen bir kiracı seçin.", $"{prefix}.{nameof(member.TenantId)}"));
            if (member.Area <= 0)
                errors.Add(new ValidationError("m² sıfırdan büyük olmalıdır.", $"{prefix}.{nameof(member.Area)}"));

            LeaseLineItemValidationRules.AddErrors(
                member.LeaseLineItems
                    .Where(lineItem => !input.IsRentFree
                        || !string.Equals(lineItem.ChargeTypeCode, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase))
                    .ToList(),
                $"{prefix}.{nameof(member.LeaseLineItems)}",
                errors);
        }

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
