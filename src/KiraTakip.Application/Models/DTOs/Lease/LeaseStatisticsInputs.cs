using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

public sealed record LeaseAmountPrimaryAreaDto(int LeaseAreaId, int SpaceId, decimal SpaceArea, decimal RentedArea);

public sealed record LeaseAmountContextDto(
    int LeaseId,
    int TenantId,
    bool IsRentFree,
    DateTime StartDate,
    bool IsInLeaseGroup,
    LeaseAmountPrimaryAreaDto? PrimaryArea);

public sealed record GetLeaseMonthlyAmountInput(LeaseAmountContextDto Lease);
public sealed record GetLeaseMonthlyAmountAtMonthInput(LeaseAmountContextDto Lease, DateTime Month);
public sealed record GetLeaseMonthlyAmountsInput(IReadOnlyCollection<LeaseAmountContextDto> Leases);
public sealed record GetLeaseAnnualAmountInput(LeaseAmountContextDto Lease);

public sealed record GetLeaseActiveStateInput(LeaseStatus Status, DateTime StartDate, DateTime EndDate);
public sealed record GetLeaseRemainingDaysInput(DateTime EndDate);
public sealed record GetLeaseDurationPercentageInput(DateTime StartDate, DateTime EndDate);
