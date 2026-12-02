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
    public const string TerminationDateOutOfRange = "Lease.TerminationDateOutOfRange";
    public const string PositiveRentRateRequired = "Lease.PositiveRentRateRequired";
    public const string ActiveRentChargeTypeRequired = "Lease.ActiveRentChargeTypeRequired";
    public const string RatePreviewChanged = "Lease.RatePreviewChanged";
    public const string RateDecisionRequired = "Lease.RateDecisionRequired";
    public const string RateDecisionInvalid = "Lease.RateDecisionInvalid";
    public const string RateDecisionsWithoutRateUpdate = "Lease.RateDecisionsWithoutRateUpdate";
    public const string RentNotChargedForbidden = "Lease.RentNotChargedForbidden";
    public const string RateCoverageIncomplete = "Lease.RateCoverageIncomplete";
    public const string StoreMismatch = "Lease.PaymentStoreMismatch";
    public const string RegenerationPreviewChanged = "Lease.RegenerationPreviewChanged";
    public const string GroupConcurrencyConflict = "LeaseGroup.ConcurrencyConflict";
}
