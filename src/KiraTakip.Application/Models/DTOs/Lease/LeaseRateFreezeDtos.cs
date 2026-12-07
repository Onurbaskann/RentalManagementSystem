using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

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
    IReadOnlyList<LeaseRateFreezeLine> Lines)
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
    decimal MonthlyTotalWithKdv);

public sealed record LeaseGroupApprovalPreviewDto(
    int GroupId,
    IReadOnlyList<LeaseApprovalPreviewDto> Leases);
