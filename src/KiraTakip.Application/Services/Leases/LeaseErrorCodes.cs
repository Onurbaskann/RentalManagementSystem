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
    public const string MultiSpaceApprovalDisabled = "Lease.MultiSpaceApprovalDisabled";
    public const string TerminationDateOutOfRange = "Lease.TerminationDateOutOfRange";
    public const string GroupConcurrencyConflict = "LeaseGroup.ConcurrencyConflict";
}
