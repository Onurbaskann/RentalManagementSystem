using KiraTakip.Models.Enums;
using LeaseEntity = KiraTakip.Models.Entities.Lease;

namespace KiraTakip.Models.Dtos.Lease;

public sealed record BuildLeaseRateFreezePlanByIdInput(int LeaseId, DateTime EffectiveFrom, int FreezeYear);

public sealed record BuildLeaseRateFreezePlanInput(
    LeaseEntity Lease, DateTime EffectiveFrom, int FreezeYear, bool ReuseDraftRows = true);

public sealed record LeaseRateFreezePlanDecisionsInput(
    LeaseRateFreezePlan Plan, IReadOnlyList<LeaseRateFreezeDecision> Decisions);

public sealed record GetLeaseRateStoreMismatchesInput(
    LeaseEntity Lease, DateTime EffectiveFrom, DateTime EndDate, IReadOnlyList<LeaseExtensionRateLineDto> Lines);

public sealed record GetLeaseRateApprovalPreviewInput(LeaseEntity Lease);

public sealed record GetLeaseRateExtensionPreviewInput(LeaseEntity Lease, DateTime NewEndDate);

public sealed record GetLeaseRegenerationRatesInput(LeaseEntity Lease, DateTime StartMonth);

public sealed record ApplyLeaseRateRegenerationInput(
    LeaseEntity Lease, DateTime StartMonth, IReadOnlyList<LeaseRateFreezeDecision> Decisions, bool CanOverrideRate);

public sealed record ApplyLeaseRateExtensionInput(
    LeaseEntity Lease, DateTime NewEndDate, IReadOnlyList<LeaseRateFreezeDecision> Decisions, bool CanOverrideRate);

public sealed record LeaseRateFreezeDecision(
    int LeaseAreaId,
    int ChargeTypeId,
    bool NotCharged,
    CalculationMethod? CalculationMethod = null,
    decimal? UnitValue = null,
    decimal? KdvRate = null);

public sealed record LeaseRateFreezeArea(
    int LeaseAreaId,
    int SpaceId,
    string Name,
    string Path,
    decimal RentedArea,
    decimal SpaceArea);

public sealed record LeaseRateFreezeLine(
    int LeaseAreaId,
    int SpaceId,
    string AreaName,
    string AreaPath,
    int ChargeTypeId,
    string ChargeTypeName,
    string ChargeTypeCode,
    ChargeTypeBehavior Behavior,
    LeaseRateSource? Source,
    CalculationMethod? CalculationMethod,
    decimal? UnitValue,
    decimal? KdvRate,
    int? SourceSpaceId,
    int? SourceSpaceRateId,
    int? SourceRateScheduleId,
    bool IsMissing,
    bool BlocksApproval);

public sealed record LeaseRateFreezePlan(
    int LeaseId,
    int TenantId,
    int TenantCategoryId,
    bool IsRentFree,
    DateTime LeaseStartDate,
    DateTime EffectiveFrom,
    int FreezeYear,
    IReadOnlyList<LeaseRateFreezeArea> Areas,
    IReadOnlyList<LeaseRateFreezeLine> Lines,
    bool IsInLeaseGroup,
    BillingPeriod BillingPeriod = BillingPeriod.Monthly)
{
    public IReadOnlyList<LeaseRateFreezeLine> MissingLines => Lines.Where(line => line.IsMissing).ToList();
}

public sealed record LeaseApprovalSummary(
    decimal MonthlyRentAmount,
    bool IsKdvApplied,
    decimal MonthlyTotalAmount,
    decimal MonthlyTotalWithKdv);

public sealed record LeaseApprovalPreviewDto(
    int LeaseId,
    int TenantId,
    LeaseRateFreezePlan Plan,
    IReadOnlyList<string> BlockingMessages,
    decimal MonthlyRentAmount,
    bool IsKdvApplied,
    decimal MonthlyTotalAmount,
    decimal MonthlyTotalWithKdv,
    BillingPeriod BillingPeriod = BillingPeriod.Monthly);

public sealed record LeaseGroupApprovalPreviewDto(
    int GroupId,
    IReadOnlyList<LeaseApprovalPreviewDto> Leases);
