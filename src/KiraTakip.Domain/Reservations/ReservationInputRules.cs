using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Reservations;

public static class ReservationInputRules
{
    public const int RateFreeDurationMinMinutes = 0;
    public const int RateFreeDurationMaxMinutes = 1440;
    public const int RateBillingPeriodMinMinutes = 1;
    public const int RateBillingPeriodMaxMinutes = 1440;
    public const decimal RatePeriodRateMin = 0m;
    public const decimal RatePeriodRateMax = 9_999_999_999_999_999.99m;
    public const int RatePeriodRateDecimals = 2;
    public const decimal RatePeriodRateStep = 0.01m;
    public const int RateRuleDescriptionMaxLength = 300;
    public const int OverrideReasonMaxLength = 450;
    public const int AttendeeEmailMaxLength = 256;

    public static bool IsValidFreeDuration(int minutes)
        => minutes >= RateFreeDurationMinMinutes && minutes <= RateFreeDurationMaxMinutes;

    public static bool IsValidBillingPeriod(int minutes)
        => minutes >= RateBillingPeriodMinMinutes && minutes <= RateBillingPeriodMaxMinutes;

    public static bool IsPeriodRateAtLeastMin(decimal periodRate)
        => periodRate >= RatePeriodRateMin;

    public static bool HasValidPeriodRateDecimals(decimal periodRate)
        => FieldRules.HasAtMostDecimals(periodRate, RatePeriodRateDecimals);

    public static bool IsPeriodRateAtMostMax(decimal periodRate)
        => periodRate <= RatePeriodRateMax;

    public static bool IsValidRateRuleDescription(string? description)
        => FieldRules.IsWithinMaxLength(description, RateRuleDescriptionMaxLength);

    public static bool IsValidOverrideReason(string? reason)
        => FieldRules.IsWithinMaxLength(reason, OverrideReasonMaxLength);

    public static bool IsValidAttendeeEmail(string? email)
        => FieldRules.IsRequired(email)
            && FieldRules.IsWithinMaxLength(email, AttendeeEmailMaxLength)
            && FieldRules.IsEmail(email)
            && System.Net.Mail.MailAddress.TryCreate(email, out var parsed)
            && string.Equals(parsed.Address, email!.Trim(), StringComparison.OrdinalIgnoreCase);
}
