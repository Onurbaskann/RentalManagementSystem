namespace KiraTakip.Services.Leases;

public static class LeaseErrorCodes
{
    public const string SpaceRequired = "Lease.SpaceRequired";
    public const string DuplicateSpace = "Lease.DuplicateSpace";
    public const string NestedSpaces = "Lease.NestedSpaces";
    public const string SpaceOccupied = "Lease.SpaceOccupied";
    public const string PreAllocationListChanged = "Lease.PreAllocationListChanged";
    public const string PreAllocationOutOfScope = "Lease.PreAllocationOutOfScope";
    public const string PreAllocationRemovalNotConfirmed = "Lease.PreAllocationRemovalNotConfirmed";
    public const string SpaceNotRentable = "Lease.SpaceNotRentable";
    public const string OverrideRateForbidden = "Lease.OverrideRateForbidden";
    public const string BilledAreaForbidden = "Lease.BilledAreaForbidden";
    public const string BilledAreaSpaceNotSelected = "Lease.BilledAreaSpaceNotSelected";
    public const string BilledAreaDuplicate = "Lease.BilledAreaDuplicate";
    public const string TerminationDateOutOfRange = "Lease.TerminationDateOutOfRange";
    public const string PositiveRentRateRequired = "Lease.PositiveRentRateRequired";
    public const string ActiveRentChargeTypeRequired = "Lease.ActiveRentChargeTypeRequired";
    public const string RatePreviewChanged = "Lease.RatePreviewChanged";
    public const string RateDecisionRequired = "Lease.RateDecisionRequired";
    public const string RateDecisionInvalid = "Lease.RateDecisionInvalid";
    public const string RentNotChargedForbidden = "Lease.RentNotChargedForbidden";
    public const string RateCoverageIncomplete = "Lease.RateCoverageIncomplete";
    public const string StoreMismatch = "Lease.PaymentStoreMismatch";
    public const string RegenerationPreviewChanged = "Lease.RegenerationPreviewChanged";
    public const string InflationRateNegative = "Lease.InflationRateNegative";
    public const string InflationRateTooLarge = "Lease.InflationRateTooLarge";
    public const string InflationRatePrecision = "Lease.InflationRatePrecision";
    public const string ActivityDescriptionTooLong = "LeaseActivityLog.DescriptionTooLong";
    public const string TerminationReasonRequired = "Lease.TerminationReasonRequired";
    public const string GroupTerminationReasonRequired = "LeaseGroup.TerminationReasonRequired";
    public const string TerminationReasonTooLong = "Lease.TerminationReasonTooLong";
    public const string InvalidDueDateRuleType = "Lease.InvalidDueDateRuleType";
    public const string DuplicateChargeType = "Lease.DuplicateChargeType";
    public const string RegenerationStartDateRequired = "Lease.RegenerationStartDateRequired";
    public const string RegenerationStartNotPeriodStart = "Lease.RegenerationStartNotPeriodStart";
    public const string ExtensionEndNotPeriodEnd = "Lease.ExtensionEndNotPeriodEnd";
    public const string RentIncreaseAmountNegative = "RentIncrease.CurrentAmountNegative";
    public const string RentIncreaseAmountTooLarge = "RentIncrease.CurrentAmountTooLarge";
    public const string RentIncreaseInflationRateNegative = "RentIncrease.InflationRateNegative";
    public const string RentIncreaseInflationRateTooLarge = "RentIncrease.InflationRateTooLarge";
    public const string RentIncreaseInflationRatePrecision = "RentIncrease.InflationRatePrecision";
    public const string RentIncreaseInvalidVatRate = "RentIncrease.InvalidVatRate";
    public const string GroupConcurrencyConflict = "LeaseGroup.ConcurrencyConflict";
}
