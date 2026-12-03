using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Validators;

internal static class LeaseInputValidationRules
{
    public static void AddInflationRateErrors(
        bool applyInflation, decimal? inflationRate, string field, ICollection<ValidationError> errors)
    {
        if (!applyInflation || inflationRate is not { } rate) return;
        if (!LeaseInputRules.IsInflationRateNotNegative(rate))
            errors.Add(new ValidationError("TÜFE oranı negatif olamaz.", field));
        else if (!LeaseInputRules.IsInflationRateAtMostMax(rate))
            errors.Add(new ValidationError(
                $"TÜFE oranı en fazla {LeaseInputRules.InflationRateMax:0.##} olabilir.", field));
        else if (!LeaseInputRules.IsInflationRateWithinPrecision(rate))
            errors.Add(new ValidationError(
                $"TÜFE oranı en fazla {LeaseInputRules.InflationRateDecimals} ondalıklı olmalıdır.", field));
    }

    public static void AddVatRateErrors(
        bool applyVat, decimal? vatRate, string field, ICollection<ValidationError> errors)
    {
        if (applyVat && vatRate is { } rate && !LeaseInputRules.IsValidVatRate(rate))
            errors.Add(new ValidationError(KiraTakip.Domain.Financial.VatPolicy.InvalidRateMessage, field));
    }

    public static void AddActivityDescriptionErrors(
        string? description, string field, ICollection<ValidationError> errors, string label = "Açıklama")
    {
        if (!LeaseInputRules.IsValidActivityDescription(description?.Trim()))
            errors.Add(new ValidationError(
                $"{label} en fazla {LeaseInputRules.ActivityDescriptionMaxLength} karakter olabilir.", field));
    }

    public static void AddTerminationReasonErrors(string? reason, string field, ICollection<ValidationError> errors)
    {
        if (!LeaseInputRules.IsTerminationReasonProvided(reason))
            errors.Add(new ValidationError("Fesih nedeni zorunludur.", field));
        else if (!LeaseInputRules.IsTerminationReasonWithinLimit(reason))
            errors.Add(new ValidationError(
                $"Fesih nedeni en fazla {LeaseInputRules.TerminationReasonMaxLength} karakter olabilir.", field));
    }

    public static void AddDueDateRuleTypeErrors(
        DueDateRuleType ruleType, string field, ICollection<ValidationError> errors)
    {
        if (!LeaseInputRules.IsValidDueDateRuleType(ruleType))
            errors.Add(new ValidationError("Geçerli bir vade kuralı seçilmelidir.", field));
    }

    public static void AddDueDayErrors(int dueDay, string field, ICollection<ValidationError> errors)
    {
        if (!LeaseInputRules.IsValidDueDay(dueDay))
            errors.Add(new ValidationError("Vade günü 1-31 arasında olmalıdır.", field));
    }

    public static void AddStartDateErrors(DateTime startDate, string field, ICollection<ValidationError> errors)
    {
        if (!LeaseInputRules.IsStartDateProvided(startDate))
            errors.Add(new ValidationError("Başlangıç tarihi zorunludur.", field));
    }
}
