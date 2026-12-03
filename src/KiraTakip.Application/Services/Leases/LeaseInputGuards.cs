using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Enums;

namespace KiraTakip.Services.Leases;

internal static class LeaseInputGuards
{
    public static void EnsureInflationRate(decimal? inflationRate, string field = "InflationRate")
    {
        if (inflationRate is not { } rate) return;
        Guard.InvalidField(
            !LeaseInputRules.IsInflationRateNotNegative(rate),
            field,
            "TÜFE oranı negatif olamaz.",
            LeaseErrorCodes.InflationRateNegative);
        Guard.InvalidField(
            !LeaseInputRules.IsInflationRateAtMostMax(rate),
            field,
            $"TÜFE oranı en fazla {LeaseInputRules.InflationRateMax:0.##} olabilir.",
            LeaseErrorCodes.InflationRateTooLarge);
        Guard.InvalidField(
            !LeaseInputRules.IsInflationRateWithinPrecision(rate),
            field,
            $"TÜFE oranı en fazla {LeaseInputRules.InflationRateDecimals} ondalıklı olmalıdır.",
            LeaseErrorCodes.InflationRatePrecision);
    }

    public static void EnsureActivityDescription(string? description, string field = "Description")
        => Guard.InvalidField(
            !LeaseInputRules.IsValidActivityDescription(description),
            field,
            $"Açıklama en fazla {LeaseInputRules.ActivityDescriptionMaxLength} karakter olabilir.",
            LeaseErrorCodes.ActivityDescriptionTooLong);

    public static void EnsureTerminationReason(
        string? reason,
        string requiredCode = LeaseErrorCodes.TerminationReasonRequired)
    {
        Guard.InvalidField(
            !LeaseInputRules.IsTerminationReasonProvided(reason),
            "TerminationReason",
            "Fesih nedeni zorunludur.",
            requiredCode);
        Guard.InvalidField(
            !LeaseInputRules.IsTerminationReasonWithinLimit(reason),
            "TerminationReason",
            $"Fesih nedeni en fazla {LeaseInputRules.TerminationReasonMaxLength} karakter olabilir.",
            LeaseErrorCodes.TerminationReasonTooLong);
    }

    public static void EnsureDueDateRuleType(DueDateRuleType ruleType, string field = "DueDateRuleType")
        => Guard.InvalidField(
            !LeaseInputRules.IsValidDueDateRuleType(ruleType),
            field,
            "Geçerli bir vade kuralı seçilmelidir.",
            LeaseErrorCodes.InvalidDueDateRuleType);
}
