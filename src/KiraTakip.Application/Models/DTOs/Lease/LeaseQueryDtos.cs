using KiraTakip.Models.Common;
using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

public record GetLeasesInput(string? Filter = null);

public record GetPagedLeasesInput(
    TableQuery Query,
    string? Filter = null);

public record GetTerminatedLeaseCountInput();

public record GetLeaseDetailsInput(int LeaseId);

public sealed record FindLeaseExpirationCandidatesInput(int BatchSize);

public sealed record ExpireLeaseInput(int LeaseId);

public sealed record GetLeaseDepositRefundStatusInput(int LeaseId);
public record GetTenantLeaseDetailsInput(
    int LeaseId,
    int TenantId);
public record GetLeasesByTenantInput(int TenantId);
public record GetSameAreaLeasesInput(int LeaseId);
public record GetSpaceLeasesPageInput(int SpaceId, TableQuery Query);
public record GetSpaceLeaseCountInput(int SpaceId);
public record GetSpaceLeaseSummariesInput(IReadOnlyCollection<int> SpaceIds);

public record SpaceActiveTenantRow(
    int SpaceId,
    int LeaseId,
    int TenantId,
    string TenantName,
    bool IsVisible,
    int? LeaseGroupId,
    LeaseStatus Status,
    DateTime StartDate,
    DateTime EndDate,
    DateTime? TerminationDate);

public record SpaceLeaseSummaryDto(string TenantLabel, int? LeaseId, int? LeaseGroupId, bool IsExpiringSoon);
public record GetLeaseDepositsInput(
    IReadOnlyCollection<int> LeaseIds,
    int? TenantId = null);
public record GetLeaseSummaryInput(
    int LeaseId,
    int TenantId,
    int SpaceId,
    decimal SpaceArea,
    DateTime StartDate,
    DateTime EndDate,
    LeaseStatus Status,
    DateTime CurrentTime,
    bool IsRentFree = false,
    BillingPeriod? BillingPeriod = null);

public record LeaseSummaryDto(
    int RemainingDays,
    decimal MonthlyAmount,
    decimal AnnualAmount,
    bool IsActive,
    double DurationPercentage,
    OccupancyStatus UnitStatus);

public record LeaseRateOverrideInput(
    int ChargeTypeId,
    decimal UnitValue,
    CalculationMethod CalculationMethod,
    decimal VatRate);

public record LeaseSpaceContextDto(
    int SpaceId,
    string Code,
    string Name,
    string TypeName,
    SpaceUsage Usage,
    decimal Area,
    string Path,
    string NamePath,
    bool IsActive);

public record LeaseSpaceOptionDto(
    int Id,
    string Name,
    string NamePath,
    decimal Area);

public record TenantLeaseAreaPathsDto(string LeaseNo, IReadOnlyList<string> AreaPaths);

public record TenantLeaseCoverageDto(string LeaseNo, IReadOnlyList<IReadOnlyList<int>> AreaCoveredBy);

public record LeaseOwnerContextDto(int TenantId, IReadOnlyList<string> SpacePaths);

public record LeasePricingIdentityDto(int SpaceId, int TenantId);

// Taslak/revizyon aşamasındaki sözleşmenin belge yükleme bağlamı: sahibi (CreatedBy), kiracı, alan yolları ve durum.
public record LeaseDraftUploadContextDto(
    string OwnerUserId,
    int TenantId,
    IReadOnlyList<string> SpacePaths,
    LeaseStatus Status);

public record ExtendLeaseInput(
    int LeaseId,
    DateTime NewEndDate,
    bool IsVatApplied,
    decimal VatRate,
    decimal? InflationRate,
    string? Description,
    IReadOnlyCollection<LeaseRateOverrideInput> RateOverrides,
    IReadOnlyList<LeaseRateFreezeDecision>? RateDecisions = null);

public record TerminateLeaseInput(
    int LeaseId,
    DateTime TerminationDate,
    string TerminationReason,
    string? Description);

public record UpdateLeaseDueDateInput(
    int LeaseId,
    int PaymentGraceDays,
    string? Description);

public record RegenerateLeaseInput(
    int LeaseId,
    DateTime StartDate,
    IReadOnlyCollection<LeaseRateOverrideInput> RateOverrides,
    IReadOnlyCollection<LeaseRateFreezeDecision>? RateDecisions = null,
    string? ProtectedSignature = null);

public record GenerateLeaseChargesInput(
    int LeaseId,
    IReadOnlyDictionary<DateTime, int>? ReplacedChargeIdsByPeriod = null);
public record RegenerateLeaseChargesInput(
    int LeaseId,
    DateTime StartDate,
    string? ProtectedSignature = null);
public record OpenRateDifferenceInput(int LeaseId, DateTime PeriodStart, string Description);
public record CancelFutureLeaseChargesInput(int LeaseId, DateTime TerminationDate);
public record RecalculateLeaseDueDatesInput(int LeaseId);
public record ComposeLeaseLineItemsInput(
    int SpaceId,
    int TenantId,
    DateTime Period,
    int? LeaseId = null,
    BillingPeriod BillingPeriod = BillingPeriod.Monthly);

public record CalculateInflationAdjustedAmountInput(decimal CurrentAmount, decimal InflationRate);
public record CalculateVatAmountInput(decimal AmountExcludingVat, decimal VatRate);
public record CalculateVatIncludedAmountInput(decimal AmountExcludingVat, decimal VatRate);
public record CalculateRentIncreaseInput(
    decimal CurrentRentAmount,
    decimal? InflationRate,
    bool ApplyVat,
    decimal? VatRate);

public sealed record LeaseFormSettingsDto(bool AnchoredMonthlyPeriods);
