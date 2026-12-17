using KiraTakip.Domain.Common;
using KiraTakip.Domain.Financial;
using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Leases;

public static class LeaseInputRules
{
    public const decimal InflationRateMin = 0m;
    public const decimal InflationRateMax = 999.99m;
    public const int InflationRateDecimals = 2;
    public const decimal InflationRateStep = 0.01m;
    public const decimal RentAmountMin = 0m;
    public const decimal RentAmountMax = 999_999_999.99m;
    public const int ActivityDescriptionMaxLength = 1000;
    public const int TerminationReasonMaxLength = 500;
    public const int ExplanationMaxLength = 1000;

    public static bool IsInflationRateNotNegative(decimal rate) => rate >= InflationRateMin;

    public static bool IsInflationRateAtMostMax(decimal rate) => rate <= InflationRateMax;

    public static bool IsInflationRateWithinPrecision(decimal rate)
        => FieldRules.HasAtMostDecimals(rate, InflationRateDecimals);

    public static bool IsValidInflationRate(decimal rate)
        => FieldRules.IsInRange(rate, InflationRateMin, InflationRateMax);

    public static bool IsAmountWithinPrecision(decimal amount) => FieldRules.HasAtMostDecimals(amount, 2);

    public static bool IsRentAmountNotNegative(decimal amount) => amount >= RentAmountMin;

    public static bool IsRentAmountAtMostMax(decimal amount) => amount <= RentAmountMax;

    public static bool IsValidVatRate(decimal vatRate) => VatPolicy.IsValidRate(vatRate);

    public static bool IsValidActivityDescription(string? description)
        => FieldRules.IsWithinMaxLength(description, ActivityDescriptionMaxLength);

    public static bool IsTerminationReasonProvided(string? reason) => FieldRules.IsRequired(reason);

    public static bool IsTerminationReasonWithinLimit(string? reason)
        => FieldRules.IsWithinMaxLength(reason, TerminationReasonMaxLength);

    public static bool IsValidDueDateRuleType(DueDateRuleType ruleType)
        => FieldRules.IsDefinedEnum(ruleType);

    public static bool IsValidBillingPeriod(BillingPeriod period)
        => period is BillingPeriod.Monthly or BillingPeriod.Quarterly or BillingPeriod.Yearly;

    public static bool IsDueDateRuleAllowedForPeriod(BillingPeriod period, DueDateRuleType ruleType, int dueDay)
        => period == BillingPeriod.Monthly
            || (ruleType == DueDateRuleType.PeriodStartOffset && dueDay == 1);

    public static bool IsTufeIncreaseAllowed(DateTime startDate, DateTime endDate)
        => endDate.Date > startDate.Date.AddYears(1).AddDays(-1);

    public static bool IsValidDueDay(int dueDay) => LeaseSchedulePolicy.IsValidDueDay(dueDay);

    public static bool IsStartDateProvided(DateTime startDate) => FieldRules.IsDateProvided(startDate);

    public static bool HasDuplicateChargeType(IEnumerable<int> chargeTypeIds)
    {
        var seen = new HashSet<int>();
        return chargeTypeIds.Any(id => !seen.Add(id));
    }
}
